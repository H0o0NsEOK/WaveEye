using WaveEye.Api.Clients;
using WaveEye.Api.Errors;
using WaveEye.Api.Options;
using WaveEye.Api.Repositories;

namespace WaveEye.Api.Services;

/// <summary>
/// 회원 탈퇴. 설계 규칙: Storage 영상을 먼저 지운 뒤 Auth 사용자를 삭제한다.
///
/// 순서가 중요한 이유:
///   사용자를 먼저 지우면 CASCADE로 measurements가 사라져서 "어떤 영상이 이 사람 것인지" 기록이 없어지고,
///   영상 삭제가 실패했을 때 다시 찾아 지울 방법이 없다(얼굴 영상이 주인 없이 남음).
///   영상을 먼저 지우면, 중간에 실패해도 계정이 남아 있으니 사용자가 탈퇴를 다시 시도할 수 있다.
/// </summary>
public class AccountService(
    AccountRepository accountRepository,
    SupabaseStorageClient storageClient,
    SupabaseAuthAdminClient authAdminClient,
    ILogger<AccountService> logger)
{
    public async Task DeleteAccountAsync(Guid userId, CancellationToken ct)
    {
        if (!storageClient.IsConfigured || !authAdminClient.IsConfigured)
        {
            logger.LogError("Supabase:ServiceRoleKey가 없어 회원 탈퇴를 처리할 수 없습니다.");
            throw ApiException.ServiceUnavailable("ACCOUNT_DELETION_UNAVAILABLE",
                "지금은 탈퇴를 처리할 수 없습니다. 잠시 후 다시 시도하세요.");
        }

        try
        {
            // 1) 영상 파일 전부 삭제
            var files = await accountRepository.ListUserFilesAsync(MeasurementOptions.Bucket, userId, ct);
            await storageClient.DeleteAsync(MeasurementOptions.Bucket, files, ct);

            // 2) Auth 사용자 삭제 → DB 데이터는 FK CASCADE로 함께 삭제
            await authAdminClient.DeleteUserAsync(userId, ct);

            logger.LogInformation("회원 탈퇴 완료. UserId={UserId}, 삭제한 파일 {FileCount}개", userId, files.Count);
        }
        catch (HttpRequestException ex)
        {
            logger.LogError(ex, "회원 탈퇴 실패. UserId={UserId}", userId);
            throw ApiException.ServiceUnavailable("ACCOUNT_DELETION_FAILED",
                "탈퇴 처리 중 문제가 생겼습니다. 잠시 후 다시 시도하세요.");
        }
    }
}
