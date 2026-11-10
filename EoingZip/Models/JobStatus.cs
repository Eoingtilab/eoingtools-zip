namespace EoingZip.Models;

/// <summary>
/// 작업 상태 (EZ-C11: 이해되는 진행 상태)
/// </summary>
public enum JobStatus
{
    Pending,       // 대기 중
    Scanning,      // 목록 확인 중
    Extracting,    // 압축 해제 중
    Compressing,   // 압축 중
    Verifying,     // 확인 중
    Finalizing,    // 저장 마무리
    WaitingInput,  // 입력 대기 (암호 등)
    Completed,     // 완료
    Failed,        // 실패
    PartiallyFailed // 일부 실패
}
