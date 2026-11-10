using System;
using System.Collections.Generic;

namespace EoingZip.Models;

/// <summary>
/// 단일 압축/해제 작업 (EZ-C04: 작업 대기열 단위)
/// </summary>
public class CompressionJob
{
    public Guid Id { get; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public JobType Type { get; set; }
    public JobStatus Status { get; set; } = JobStatus.Pending;
    public List<string> SourcePaths { get; set; } = new();
    public string DestinationPath { get; set; } = string.Empty;
    public string? Password { get; set; } // 이번 작업에만 적용 (EZ-C05)
    public bool ReusePasswordForBundle { get; set; } // 이번 묶음에 같은 암호 적용
    public long TotalBytes { get; set; }
    public long ProcessedBytes { get; set; }
    public double Percentage => TotalBytes > 0 ? (double)ProcessedBytes / TotalBytes * 100 : 0;
    public TimeSpan? EstimatedRemaining { get; set; }
    public string? ErrorMessage { get; set; }
    public string? ErrorActionHint { get; set; } // "다시 입력", "위치 변경" 등
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? CompletedAt { get; set; }
    public string? OutputFolder { get; set; } // 결과 폴더 (EZ-C09)
    public List<string> OutputFiles { get; set; } = new();
    public bool IsCancelled { get; set; }
}

public enum JobType
{
    Extract,
    Compress,
    SplitZip // EZ-C07: 보내기용 독립 ZIP 나눠 담기
}
