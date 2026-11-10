using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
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
    private readonly object _lock = new();

    public ObservableCollection<CompressionJob> Jobs => _jobs;

    public JobQueueService(int maxConcurrency = 2)
    {
        _concurrencyLimiter = new SemaphoreSlim(maxConcurrency);
    }

    public void Enqueue(CompressionJob job)
    {
        lock (_lock)
        {
            _jobs.Add(job);
        }
        _ = ProcessQueueAsync();
    }

    public void CancelJob(Guid jobId)
    {
        CompressionJob? job;
        lock (_lock)
        {
            job = _jobs.FirstOrDefault(j => j.Id == jobId);
        }
        if (job != null)
        {
            job.IsCancelled = true;
            job.Status = JobStatus.Failed;
        }
    }

    public void RetryFailed(Guid jobId)
    {
        CompressionJob? job;
        lock (_lock)
        {
            job = _jobs.FirstOrDefault(j => j.Id == jobId && j.Status == JobStatus.Failed);
        }
        if (job != null)
        {
            job.Status = JobStatus.Pending;
            job.ErrorMessage = null;
            job.IsCancelled = false;
            _ = ProcessQueueAsync();
        }
    }

    /// <summary>
    /// 대기 중인 작업의 순서를 변경합니다.
    /// </summary>
    public void ReorderJob(Guid jobId, int newIndex)
    {
        lock (_lock)
        {
            var job = _jobs.FirstOrDefault(j => j.Id == jobId);
            if (job == null || newIndex < 0 || newIndex >= _jobs.Count)
                return;

            _jobs.Remove(job);
            _jobs.Insert(Math.Min(newIndex, _jobs.Count), job);
        }
    }

    private async Task ProcessQueueAsync()
    {
        await _concurrencyLimiter.WaitAsync();
        try
        {
            List<CompressionJob> pending;
            lock (_lock)
            {
                pending = _jobs.Where(j => j.Status == JobStatus.Pending && !j.IsCancelled).ToList();
            }

            foreach (var job in pending)
            {
                if (job.IsCancelled) continue;
                // 실제 작업 실행은 상위 ViewModel에서 담당
                await Task.Delay(50); // placeholder
            }
        }
        finally
        {
            _concurrencyLimiter.Release();
        }
    }
}
