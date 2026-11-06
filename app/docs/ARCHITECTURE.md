# Proposed architecture

- Android client: C# / .NET MAUI
- Authentication, relational records, private file storage: Supabase Auth + PostgreSQL/RLS + Storage
- Analysis API: ASP.NET Core Web API (server-issued upload path; job status endpoint)
- Worker: Python/OpenCV/PyTorch, rPPG-Toolbox POS/CHROM baseline for HR, upper-body ROI + optical-flow signal for RR
- Results: window-level HR and RR status independently VALID/HOLD; null estimates for HOLD; retain reason codes and model version for traceability

## Security constraints
- Never embed Supabase service-role keys in the app.
- Use authenticated user JWT and RLS policies for user-owned data.
- Store video in a private bucket; default delete original video after analysis.
- Keep only anonymous subject codes for evaluation data.
- HR/RR are wellness estimates, not diagnostic outputs.

## Open decisions to resolve
- Confirm Supabase schema and exact database enum names against table specification.
- Confirm server/worker hosting and API contract.
- Confirm consent wording, video duration, window/stride, quality thresholds, retention duration.
- Confirm licenses/usage restrictions for every public dataset and algorithm repository.
