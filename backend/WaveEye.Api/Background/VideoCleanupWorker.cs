using Microsoft.Extensions.Options;
using WaveEye.Api.Clients;
using WaveEye.Api.Models;
using WaveEye.Api.Options;
using WaveEye.Api.Repositories;

namespace WaveEye.Api.Background;

/// <summary>
/// 영상 삭제·정리 백그라운드 작업. 서버가 켜져 있는 동안 IntervalSeconds마다 반복한다.
///
/// BackgroundService: ASP.NET Core가 서버 시작 시 ExecuteAsync를 실행하고, 서버 종료 시 stoppingToken으로 멈추라고 알린다.
/// HTTP 요청과 상관없이 돌기 때문에 "분석 끝난 영상 지우기"처럼 누가 호출하지 않아도 해야 하는 일에 쓴다.
///
/// 한 주기에 하는 일:
///   1) 오래 방치된 업로드(CREATED) → FAILED
///   2) 지울 영상 찾기 (VideoCleanupRepository.GetCandidatesAsync의 규칙)
///   3) Storage에서 삭제 → 성공 DELETED / 실패 DELETE_FAILED (다음 주기에 재시도)
/// </summary>
public class VideoCleanupWorker(
    IServiceScopeFactory scopeFactory,
    SupabaseStorageClient storageClient,
    IOptions<CleanupOptions> options,
    ILogger<VideoCleanupWorker> logger) : BackgroundService
{
    private readonly CleanupOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            logger.LogInformation("영상 정리 작업이 꺼져 있습니다(Cleanup:Enabled = false).");
            return;
        }
        if (!storageClient.IsConfigured)
        {
            // 키가 없는 팀원 PC에서도 API 서버는 정상으로 돌 수 있게, 앱을 멈추지 않고 경고만 남긴다.
            logger.LogWarning("Supabase:ServiceRoleKey가 없어 영상 정리 작업을 시작하지 않습니다.");
            return;
        }

        logger.LogInformation("영상 정리 작업 시작 (주기 {Interval}초)", _options.IntervalSeconds);

        // PeriodicTimer: 정해진 간격마다 깨어나는 타이머. 이전 주기가 끝나야 다음 주기가 시작된다(겹치지 않음).
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_options.IntervalSeconds));
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break; // 서버 종료 중
            }
            catch (Exception ex)
            {
                // 한 주기가 실패해도 작업 전체가 죽지 않게 잡고, 다음 주기에 다시 시도한다.
                logger.LogError(ex, "영상 정리 주기 실패");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>정리 1회. 테스트·수동 실행을 위해 public.</summary>
    public async Task RunOnceAsync(CancellationToken ct)
    {
        // BackgroundService는 앱 전체에서 하나(싱글턴)인데, Repository는 요청마다 만드는(Scoped) 객체다.
        // 그래서 주기마다 scope를 직접 만들어 그 안에서 꺼내 쓴다.
        await using var scope = scopeFactory.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<VideoCleanupRepository>();

        var expired = await repository.ExpireStaleUploadsAsync(_options.StaleUploadHours, ct);
        if (expired > 0)
        {
            logger.LogInformation("방치된 업로드 {Count}건을 FAILED로 정리", expired);
        }

        var candidates = await repository.GetCandidatesAsync(_options.StaleUploadHours, _options.BatchSize, ct);
        if (candidates.Count == 0) return;

        var ids = candidates.Select(c => c.MeasurementId).ToList();
        try
        {
            await storageClient.DeleteAsync(MeasurementOptions.Bucket, candidates.Select(c => c.VideoPath).ToList(), ct);
            await repository.SetVideoStatusAsync(ids, VideoStatuses.Deleted, ct);
            logger.LogInformation("영상 {Count}개 삭제", candidates.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await repository.SetVideoStatusAsync(ids, VideoStatuses.DeleteFailed, ct);
            logger.LogError(ex, "영상 {Count}개 삭제 실패 → DELETE_FAILED (다음 주기에 재시도)", candidates.Count);
        }
    }
}
