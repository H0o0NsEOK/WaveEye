# AI 리포트 해설

기록 요약(심박·호흡 평균 등)을 Claude API로 보내 3~5문장의 쉬운 한국어 해설을 받는다.

- `ai_report_eval.py`: 지시문(`SYSTEM_PROMPT`), 시험 데이터 20개(`CASES`), 답변 검사기(`check`), 시험 실행(`evaluate`)
- 지시문을 고치면 반드시 `evaluate(call_fn, repeat=3)` 로 다시 시험한다 (목표: 전부 통과)
- 백엔드는 지시문을 이 파일의 `SYSTEM_PROMPT` 에서 가져다 쓴다 (복사본을 따로 만들지 않는다)

## 호출 설정
- 모델: `claude-sonnet-5-5`
- `max_tokens=1000`, `thinking={"type": "between_tools"}`
- 답변은 `type == "text"` 블록만 이어 붙여 읽는다
- 유효 측정 3번 미만이면 호출하지 않고 고정 문장 `기록이 더 쌓이면 알려 드릴게요.`

## 시험 실행 예 (Colab)
```python
import anthropic
from google.colab import userdata
from ai_report_eval import evaluate
client = anthropic.Anthropic(api_key=userdata.get("ANTHROPIC_API_KEY"))
def call_fn(system_prompt, record_text):
    r = client.messages.create(model="claude-sonnet-5-5", max_tokens=1000,
        thinking={"type": "between_tools"}, system=system_prompt,
        messages=[{"role": "user", "content": record_text}])
    return "".join(b.text for b in r.content if b.type == "text")
evaluate(call_fn, repeat=3, show=True)
```

## 주의
- API 키는 이 저장소에 넣지 않는다. 서버 환경변수 `ANTHROPIC_API_KEY` 와 Colab Secret 에만 둔다.
- 입력 형식(기간종류/기간/비교기준 등)은 백엔드 전달서를 따른다.

## v8 (측정 상황·컨디션)
- 입력에 `상황별_평균`, `컨디션별_평균` 이 있을 때만 패턴을 한 문장 말한다 (없으면 v7과 같음)
- 키 이름에 `메모`를 쓰지 않는다 (규칙 10·금지어 검사)
- 시험 케이스 15~20번 + 검사 CAUSAL, UNKNOWN_SITUATION, SITUATION_WITHOUT_INPUT, TOO_MANY_PATTERNS
