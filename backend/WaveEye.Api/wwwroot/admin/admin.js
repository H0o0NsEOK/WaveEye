'use strict';
/*
  WaveEye 운영 현황 화면의 동작.

  흐름
    1) /admin/config 에서 Supabase 주소와 공개용 키를 받는다.
    2) 이메일·비밀번호로 Supabase에 로그인해 토큰(access token)을 받는다. 앱이 로그인하는 것과 같은 방식이다.
    3) 그 토큰을 붙여 /admin/overview 를 부른다. 서버가 "관리자 목록에 있는 사용자인지" 확인한 뒤 숫자를 준다.
    4) 30초마다 다시 불러 화면을 고친다.

  보안 메모
    - 토큰은 sessionStorage(탭을 닫으면 사라지는 저장소)에만 둔다. 비밀번호는 어디에도 저장하지 않는다.
    - 서버에서 온 글자는 모두 textContent로 넣는다(innerHTML을 쓰지 않음). 기기 이름처럼 사용자가 보낸 값에
      HTML이 섞여 있어도 글자로만 보이고 실행되지 않는다.
*/
(() => {
  const SESSION_KEY = 'waveeye.admin.session';
  const REFRESH_MS = 30_000;          // 자동 새로 고침 간격
  const TOKEN_MARGIN_MS = 60_000;     // 토큰 만료 1분 전이면 미리 새로 받는다

  let config = null;    // { supabaseUrl, supabaseKey }
  let session = null;   // { accessToken, refreshToken, expiresAt(ms), userId }
  let days = 1;
  let timer = null;
  let loading = false;
  let refreshing = null; // 토큰을 새로 받는 중이면 그 Promise (동시에 두 번 받지 않으려고)
  let newestSeen = null; // 직전 화면에 있던 가장 최근 측정 시각(ms). 이보다 새 측정을 "새로 들어옴"으로 칠한다. 기간을 바꾸면 비운다

  // 서버 커밋 링크용 저장소 주소(비공개 저장소라 팀원만 열 수 있다)
  const REPO_URL = 'https://github.com/H0o0NsEOK/WaveEye';

  const $ = (id) => document.getElementById(id);
  const views = { login: $('view-login'), forbidden: $('view-forbidden'), dashboard: $('view-dashboard') };

  // ── 화면 전환 ──────────────────────────────────────────────
  function show(name) {
    for (const [key, element] of Object.entries(views)) {
      element.hidden = key !== name;
    }
    if (name !== 'dashboard') stopTimer();
  }

  function setNotice(text) {
    const notice = $('notice');
    notice.textContent = text || '';
    notice.hidden = !text;
  }

  // ── 로그인 정보 보관 ───────────────────────────────────────
  function saveSession(next) {
    session = next;
    try {
      if (next) sessionStorage.setItem(SESSION_KEY, JSON.stringify(next));
      else sessionStorage.removeItem(SESSION_KEY);
    } catch { /* 저장소를 못 쓰는 브라우저 설정이면 이 탭에서만 유지한다 */ }
  }

  function loadSession() {
    try {
      const saved = JSON.parse(sessionStorage.getItem(SESSION_KEY) || 'null');
      if (saved && saved.accessToken && saved.refreshToken) session = saved;
    } catch { session = null; }
  }

  function toSession(body) {
    return {
      accessToken: body.access_token,
      refreshToken: body.refresh_token,
      expiresAt: Date.now() + (body.expires_in || 3600) * 1000,
      userId: body.user && body.user.id,
    };
  }

  // ── Supabase 로그인 API ────────────────────────────────────
  async function supabaseToken(grantType, payload) {
    const response = await fetch(`${config.supabaseUrl}/auth/v1/token?grant_type=${grantType}`, {
      method: 'POST',
      headers: { apikey: config.supabaseKey, 'Content-Type': 'application/json' },
      body: JSON.stringify(payload),
    });
    const body = await response.json().catch(() => ({}));
    if (!response.ok || !body.access_token) {
      const error = new Error('auth failed');
      error.status = response.status;
      throw error;
    }
    return toSession(body);
  }

  // 토큰이 곧 만료되면 refresh token으로 새 토큰을 받는다(다시 로그인하지 않아도 되게).
  async function getAccessToken(force = false) {
    if (!session) return null;
    if (!force && session.expiresAt - Date.now() > TOKEN_MARGIN_MS) return session.accessToken;

    refreshing ??= supabaseToken('refresh_token', { refresh_token: session.refreshToken })
      .then((next) => { saveSession({ ...next, userId: next.userId || session.userId }); })
      .finally(() => { refreshing = null; });
    await refreshing;
    return session.accessToken;
  }

  function logout(message) {
    const old = session;
    saveSession(null);
    show('login');
    const error = $('login-error');
    error.textContent = message || '';
    error.hidden = !message;
    // Supabase에도 로그아웃을 알려 refresh token을 못 쓰게 한다(실패해도 화면은 이미 로그아웃 상태)
    if (old && config) {
      fetch(`${config.supabaseUrl}/auth/v1/logout?scope=local`, {
        method: 'POST',
        headers: { apikey: config.supabaseKey, Authorization: `Bearer ${old.accessToken}` },
      }).catch(() => {});
    }
  }

  // ── 숫자 받아 오기 ─────────────────────────────────────────
  async function fetchOverview(token) {
    return fetch(`/admin/overview?days=${days}`, {
      headers: { Authorization: `Bearer ${token}` },
      cache: 'no-store',
    });
  }

  async function load() {
    if (loading || !session) return;
    loading = true;
    $('refresh').disabled = true;
    try {
      let token;
      try {
        token = await getAccessToken();
      } catch (error) {
        // 400·401 = refresh token이 더 이상 유효하지 않음 → 다시 로그인. 그 밖은 일시적인 연결 문제로 본다.
        if (error.status === 400 || error.status === 401) return logout('로그인이 만료되었습니다. 다시 로그인하세요.');
        throw error;
      }

      let response = await fetchOverview(token);
      if (response.status === 401) {
        // 토큰이 방금 만료됐을 수 있다 → 한 번만 새로 받아 다시 시도
        try {
          response = await fetchOverview(await getAccessToken(true));
        } catch {
          return logout('로그인이 만료되었습니다. 다시 로그인하세요.');
        }
        if (response.status === 401) return logout('로그인이 만료되었습니다. 다시 로그인하세요.');
      }

      if (response.status === 403) {
        $('forbidden-user-id').textContent = session.userId || '(알 수 없음)';
        return show('forbidden');
      }
      if (response.status === 429) {
        return setNotice('요청이 너무 많아 잠시 막혔습니다. 1분 뒤 자동으로 다시 시도합니다.');
      }
      if (!response.ok) {
        return setNotice(`서버가 숫자를 주지 못했습니다(오류 ${response.status}). 자동으로 다시 시도합니다.`);
      }

      render(await response.json());
      setNotice('');
      show('dashboard');
      startTimer();
    } catch {
      show('dashboard');
      startTimer();
      setNotice('서버에 연결하지 못했습니다. 서버가 잠들어 있었다면 깨어나는 데 최대 1분 걸립니다. 자동으로 다시 시도합니다.');
    } finally {
      loading = false;
      $('refresh').disabled = false;
    }
  }

  function startTimer() {
    if (!timer) timer = setInterval(() => { if (!document.hidden) load(); }, REFRESH_MS);
  }

  function stopTimer() {
    clearInterval(timer);
    timer = null;
  }

  // ── 표시 형식 ──────────────────────────────────────────────
  // 날짜·시각은 보는 사람의 PC 설정과 상관없이 항상 한국 시간으로 보여 준다
  const kst = new Intl.DateTimeFormat('ko-KR', {
    timeZone: 'Asia/Seoul', month: '2-digit', day: '2-digit',
    hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23',
  });

  function parts(iso) {
    const result = {};
    for (const part of kst.formatToParts(new Date(iso))) result[part.type] = part.value;
    return result;
  }

  const dateTime = (iso) => { const p = parts(iso); return `${p.month}-${p.day} ${p.hour}:${p.minute}`; };
  const clock = (iso) => { const p = parts(iso); return `${p.hour}:${p.minute}:${p.second}`; };

  function ago(iso, nowIso) {
    const minutes = Math.max(0, Math.round((new Date(nowIso) - new Date(iso)) / 60000));
    if (minutes < 1) return '방금';
    if (minutes < 60) return `${minutes}분 전`;
    if (minutes < 60 * 24) return `${Math.floor(minutes / 60)}시간 전`;
    return `${Math.floor(minutes / (60 * 24))}일 전`;
  }

  const percent = (value) => (value === null || value === undefined ? '-' : `${value}%`);
  const ratio = (part, total) => (total > 0 ? Math.round((100 * part) / total) : null);
  // 처리 시간(밀리초) → 초. 휴대폰 계산처럼 1초 안 걸리면 소수 둘째 자리까지(0.04초), 그 밖은 정수 초
  const seconds = (ms) => {
    if (ms === null || ms === undefined) return '-';
    return ms < 1000 ? `${(ms / 1000).toFixed(2)}초` : `${Math.round(ms / 1000)}초`;
  };

  // ── 화면 그리기 ────────────────────────────────────────────
  function element(tag, className, text) {
    const node = document.createElement(tag);
    if (className) node.className = className;
    if (text !== undefined) node.textContent = text;
    return node;
  }

  function setTile(id, value, unit) {
    const tile = $(id);
    tile.textContent = value;
    if (unit) tile.append(element('span', 'unit', unit));
  }

  function setMeter(id, part, total, unit, totalLabel) {
    const value = ratio(part, total);
    $(`m-${id}`).style.width = `${value ?? 0}%`;
    const text = $(`v-${id}`);
    text.textContent = '';
    if (total > 0) {
      text.append(element('b', '', `${part}${unit}`), ` / ${totalLabel}${total}${unit} (${value}%)`);
    } else {
      text.textContent = '-';
    }
  }

  function fillRows(tbodyId, rows, columns, emptyText) {
    const tbody = $(tbodyId);
    tbody.replaceChildren();
    if (rows.length === 0) {
      const cell = element('td', 'empty', emptyText);
      cell.colSpan = columns;
      const row = element('tr');
      row.append(cell);
      tbody.append(row);
      return;
    }
    tbody.append(...rows);
  }

  // 이유 칸: 쉬운 말 + 설명 + (원래 코드: 로그·DB와 맞춰 볼 때 쓴다)
  function reasonCell(item) {
    const cell = element('td');
    cell.append(element('span', '', item.label));
    const note = element('span', 'note', item.note ? `${item.note} ` : '');
    if (item.label !== item.code) note.append(element('span', 'code', item.code));
    cell.append(note);
    return cell;
  }

  // 상태 표시: 색만으로 알리지 않고 기호(●▲○)와 글자를 함께 쓴다(CSS가 data-level로 기호를 붙인다)
  function stateCell(item) {
    const cell = element('td');
    const pill = element('span', 'pill', item.stateLabel);
    pill.dataset.level = item.level;
    cell.append(pill);
    if (item.note) cell.append(element('span', 'note', item.note));
    return cell;
  }

  const oneDecimal = (value) => (value === null || value === undefined ? '-' : value.toFixed(1));

  function segmentText(item) {
    if (item.hrTotal + item.rrTotal === 0) return '-';
    return `심박 ${item.hrValid}/${item.hrTotal} · 호흡 ${item.rrValid}/${item.rrTotal}`;
  }

  // 지금 응답하는 서버 프로그램(커밋·시작 시각). 병합했는데 배포가 안 됐으면 여기 커밋이 GitHub main과 다르다
  function renderServerInfo(info, nowIso) {
    const line = $('server-info');
    line.replaceChildren('서버 프로그램 ');
    if (info.commit) {
      const link = element('a', 'code', info.commit.slice(0, 7));
      link.href = `${REPO_URL}/commit/${info.commit}`;
      link.target = '_blank';
      link.rel = 'noopener noreferrer';
      link.title = info.commit;
      line.append(link);
    } else {
      line.append(element('span', 'muted', '커밋 정보 없음'));
    }
    line.append(` · ${dateTime(info.startedAt)}에 시작 (${ago(info.startedAt, nowIso)}) · AI 해설 지시문 ${info.aiPromptVersion}`);
  }

  function render(data) {
    const { summary, analysisServer: server, segments, videos, aiReport: ai } = data;

    $('period-text').textContent = `${dateTime(data.since)} ~ ${dateTime(data.generatedAt)} (한국 시간)`;
    $('updated-text').textContent = `${clock(data.generatedAt)} 기준 · 30초마다 자동으로 새로 고침`;
    renderServerInfo(data.server, data.generatedAt);

    // 최근 측정 (최신순). 직전 화면보다 새 측정은 잠시 색으로 표시한다(처음 열었을 때는 표시하지 않음)
    const times = data.recent.map((item) => Date.parse(item.measuredAt));
    fillRows('recent-rows', data.recent.map((item, index) => {
      const row = element('tr');
      if (newestSeen !== null && times[index] > newestSeen) row.className = 'fresh';
      row.append(
        element('td', '', dateTime(item.measuredAt)),
        stateCell(item),
        element('td', '', item.modeLabel),
        element('td', '', item.device),
        element('td', '', item.appVersion || '-'),
        element('td', 'num', oneDecimal(item.hr)),
        element('td', 'num', oneDecimal(item.rr)),
        element('td', 'num', segmentText(item)),
        element('td', 'num', seconds(item.processingMs)),
      );
      return row;
    }), 9, '이 기간에 측정이 없습니다');
    newestSeen = Math.max(newestSeen ?? 0, 0, ...times);

    // AI 리포트 해설
    const today = $('ai-today');
    today.replaceChildren();
    const todayText = `${ai.todayCreated}회 (하루 한도 ${ai.dailyLimitTotal}회)`;
    // 하루 한도의 80%를 넘으면 표시(넘으면 그날은 새 해설을 만들 수 없다)
    if (ai.dailyLimitTotal > 0 && ai.todayCreated >= ai.dailyLimitTotal * 0.8) today.append(element('span', 'flag', todayText));
    else today.textContent = todayText;
    $('ai-total').textContent = `${ai.total}회`;
    $('ai-split').textContent = ai.total > 0 ? `${ai.ai}회 / ${ai.fallback}회 (Claude ${ai.aiPercent}%)` : '-';
    $('ai-users').textContent = `${ai.users}명`;
    $('ai-last').textContent = ai.lastCreatedAt
      ? `${dateTime(ai.lastCreatedAt)} (${ago(ai.lastCreatedAt, data.generatedAt)})`
      : '기록 없음';
    $('ai-versions').textContent = ai.versions.length > 0
      ? `지시문 버전별: ${ai.versions.map((v) => `${v.version} ${v.count}회`).join(' · ')} (지금 서버: ${data.server.aiPromptVersion})`
      : `이 기간에 새로 만든 해설이 없습니다. (지금 서버 지시문: ${data.server.aiPromptVersion})`;

    // 분석 서버
    $('server-status').dataset.level = server.level;
    $('server-label').textContent = server.label;
    $('server-message').textContent = server.message;
    $('server-waiting').textContent = server.waiting > 0 && server.oldestWaitingMinutes !== null
      ? `${server.waiting}건 (가장 오래 기다린 것: ${server.oldestWaitingMinutes}분째)`
      : `${server.waiting}건`;
    $('server-running').textContent = server.stuck > 0
      ? `${server.running}건 + 멈춘 것 ${server.stuck}건`
      : `${server.running}건`;
    $('server-last').textContent = server.lastFinishedAt
      ? `${dateTime(server.lastFinishedAt)} (${ago(server.lastFinishedAt, data.generatedAt)})`
      : '기록 없음';
    $('server-time').textContent = summary.avgProcessingSec === null ? '-' : `${summary.avgProcessingSec}초`;

    // 측정 요약
    setTile('t-total', summary.total, '건');
    setTile('t-completed', summary.completed, '건');
    setTile('t-failed', summary.failed, '건');
    setTile('t-progress', summary.analyzing + summary.waiting, '건');
    setTile('t-users', summary.users, '명');
    $('summary-extra').textContent =
      `영상 올리기 전(서버 분석) ${summary.notUploaded}건 · 결과 저장 전(휴대폰 분석) ${summary.resultNotSaved}건 · ` +
      `분석이 끝나기 전에 사용자가 지운 측정 ${summary.removedEarly}건 (실패로 세지 않습니다)`;

    // 분석 방식별 (항상 휴대폰 분석, 서버 분석 두 줄)
    fillRows('mode-rows', data.modes.map((item) => {
      const row = element('tr');
      row.append(
        element('td', '', item.label),
        element('td', 'num', `${item.total}건`),
        element('td', 'num', `${item.completed}건`),
        element('td', 'num', `${item.failed}건`),
        element('td', 'num', percent(item.hrValidPercent)),
        element('td', 'num', percent(item.rrValidPercent)),
        element('td', 'num', seconds(item.avgProcessingMs)),
      );
      return row;
    }), 7, '이 기간에 측정이 없습니다');

    // 값이 나온 비율
    setMeter('hr-measured', summary.hrMeasured, summary.completed, '건', '분석 완료 ');
    setMeter('rr-measured', summary.rrMeasured, summary.completed, '건', '분석 완료 ');
    setMeter('hr-seg', segments.hrValid, segments.hrTotal, '개', '');
    setMeter('rr-seg', segments.rrValid, segments.rrTotal, '개', '');

    // 분석 실패 이유
    fillRows('fail-rows', data.failures.map((item) => {
      const row = element('tr');
      row.append(reasonCell(item), element('td', 'num', `${item.count}건`));
      return row;
    }), 2, '실패한 측정이 없습니다');

    // 값을 내지 못한 구간
    fillRows('hold-rows', segments.holds.map((item) => {
      const row = element('tr');
      row.append(reasonCell(item), element('td', 'num', `${item.hr}개`), element('td', 'num', `${item.rr}개`));
      return row;
    }), 3, '값을 내지 못한 구간이 없습니다');

    // 기기별
    fillRows('device-rows', data.devices.map((item) => {
      const row = element('tr');
      const speed = element('td');
      if (item.avgFps === null) speed.textContent = '-';
      else if (item.lowFps) speed.append(element('span', 'flag', `초당 ${item.avgFps}장`));
      else speed.textContent = `초당 ${item.avgFps}장`;
      row.append(
        element('td', '', item.device),
        element('td', 'num', `${item.total}건`),
        element('td', 'num', `${item.completed}건`),
        element('td', 'num', `${item.failed}건`),
        element('td', 'num', percent(item.hrValidPercent)),
        element('td', 'num', percent(item.rrValidPercent)),
        speed,
      );
      return row;
    }), 7, '이 기간에 측정이 없습니다');
    $('device-note').hidden = !data.devices.some((item) => item.lowFps);

    // 영상 정리
    $('video-stored').textContent = `${videos.stored}개`;
    $('video-failed').textContent = `${videos.deleteFailed}건`;
  }

  // ── 버튼 연결 ──────────────────────────────────────────────
  $('login-form').addEventListener('submit', async (event) => {
    event.preventDefault();
    const button = $('login-button');
    const error = $('login-error');
    error.hidden = true;
    button.disabled = true;
    button.textContent = '로그인하는 중…';
    try {
      saveSession(await supabaseToken('password', { email: $('email').value.trim(), password: $('password').value }));
      $('password').value = '';
      await load();
    } catch (failure) {
      error.textContent = failure.status === 400
        ? '이메일 또는 비밀번호가 맞지 않습니다.'
        : failure.status === 429
          ? '로그인 시도가 너무 많습니다. 잠시 후 다시 시도하세요.'
          : '로그인하지 못했습니다. 인터넷 연결을 확인하고 다시 시도하세요.';
      error.hidden = false;
    } finally {
      button.disabled = false;
      button.textContent = '로그인';
    }
  });

  for (const button of document.querySelectorAll('.segmented button')) {
    button.addEventListener('click', () => {
      days = Number(button.dataset.days);
      newestSeen = null; // 기간이 바뀌면 목록이 통째로 바뀌므로 "새로 들어옴" 표시를 처음부터
      for (const other of document.querySelectorAll('.segmented button')) {
        other.setAttribute('aria-pressed', String(other === button));
      }
      load();
    });
  }

  $('refresh').addEventListener('click', load);
  $('logout').addEventListener('click', () => logout(''));
  $('forbidden-logout').addEventListener('click', () => logout(''));
  $('copy-user-id').addEventListener('click', async () => {
    const button = $('copy-user-id');
    try {
      await navigator.clipboard.writeText($('forbidden-user-id').textContent);
      button.textContent = '복사했습니다';
    } catch {
      button.textContent = '복사하지 못했습니다(직접 선택해 복사하세요)';
    }
  });

  // 다른 탭을 보다가 돌아오면 바로 최신 숫자를 받는다(안 보는 동안에는 서버를 부르지 않는다)
  document.addEventListener('visibilitychange', () => {
    if (!document.hidden && !views.dashboard.hidden) load();
  });

  // ── 시작 ──────────────────────────────────────────────────
  async function start() {
    try {
      const response = await fetch('/admin/config', { cache: 'no-store' });
      if (!response.ok) throw new Error('config');
      config = await response.json();
    } catch {
      show('login');
      $('login-button').disabled = true;
      const error = $('login-error');
      error.textContent = '서버 설정을 불러오지 못했습니다. 잠시 후 새로 고침 하세요(서버가 잠들어 있었다면 최대 1분).';
      error.hidden = false;
      return;
    }

    loadSession();
    if (session) await load();
    else show('login');
  }

  start();
})();
