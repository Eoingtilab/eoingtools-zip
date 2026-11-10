using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using EoingZip.Models;

namespace EoingZip.Services;

/// <summary>
/// EZ-C04: 한 화면의 작업 대기열 관리.
/// 별도 창 난립과 무제한 동시 작업을 방지합니다.
/// </summary>
public class JobQueueService
{
    private readonly ObservableCollection<CompressionJob> _jobs = new();
    private readonly SemaphoreSlim _concurrencyLimiter;
    private readonly List<Task> _runningTasks = new();

    public IReadOnlyList<CompressionJob> Jobs => _jobs;

    public JobQueueService(int maxConcurrency = 2)
    {
        _concurrencyLimiter = new SemaphoreSlim(maxConcurrency);
    }

    public void Enqueue(CompressionJob job)
    {
        _jobs.Add(job);
        _ = ProcessQueueAsync();
    }

    public void CancelJob(Guid jobId)
    {
        var job = _jobs.FirstOrDefault(j => j.Id == jobId);
        if (job != null)
        {
            job.IsCancelled = true;
            job.Status = JobStatus.Failed;
        }
    }

    public void RetryFailed(Guid jobId)
    {
        var job = _jobs.FirstOrDefault(j => j.Id == jobId);
        if (job != null && job.Status == JobStatus.Failed)
        {
            job.Status = JobStatus.Pending;
            job.ErrorMessage = null;
            _ = ProcessQueueAsync();
        }
    }

    private async Task ProcessQueueAsync()
    {
        await _concurrencyLimiter.WaitAsync();
        try
        {
            var pending = _jobs.Where(j => j.Status == JobStatus.Pending && !j.IsCancelled).ToList();
            foreach (var job in pending)
            {
                if (job.IsCancelled) continue;
                await RunJobAsync(job);
            }
        }
        finally
        {
            _concurrencyLimiter.Release();
        }
    }

    private async Task RunJobAsync(CompressionJob job)
    {
        // 실제 엔진 호출은 IArchiveEngine 구현체에서 수행
        job.Status = JobStatus.Scanning;
        await Task.Delay(100); // placeholder
        job.Status = JobStatus.Completed;
        job.CompletedAt = System.DateTime.Now;
    }
}
