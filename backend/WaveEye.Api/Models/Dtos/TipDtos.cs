namespace WaveEye.Api.Models.Dtos;

/// <summary>GET /tips/today 응답. date는 한국 날짜(yyyy-MM-dd) — 앱이 "오늘 이미 퀴즈를 풀었는지" 기억하는 데 쓴다.</summary>
public record TodayTipResponse(string Date, string Id, string Topic, string Tip, TipQuiz Quiz, string Source);

/// <summary>OX 퀴즈. answer는 "O" 또는 "X"</summary>
public record TipQuiz(string Question, string Answer, string Explanation);
