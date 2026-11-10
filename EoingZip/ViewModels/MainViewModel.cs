using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using EoingZip.Models;
using EoingZip.Services;

namespace EoingZip.ViewModels;

public class MainViewModel : INotifyPropertyChanged
{
    private readonly JobQueueService _queueService;
    private readonly StorageService _storageService;
    private readonly NameEncodingService _encodingService;
    private readonly PresetService _presetService;

    public ObservableCollection<CompressionJob> Jobs => _queueService.Jobs;

    public List<CompressionPreset> Presets => _presetService.Presets;

    private string _statusText = "파일을 넣어주세요.";
    public string StatusText
    {
        get => _statusText;
        set { _statusText = value; OnPropertyChanged(); }
    }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        set { _isBusy = value; OnPropertyChanged(); }
    }

    public MainViewModel()
    {
        _queueService = new JobQueueService(maxConcurrency: 2);
        _storageService = new StorageService();
        _encodingService = new NameEncodingService();
        _presetService = new PresetService();
    }

    public void AddFiles(List<string> filePaths)
    {
        foreach (var path in filePaths)
        {
            var job = new CompressionJob
            {
                Name = System.IO.Path.GetFileName(path),
                Type = JobType.Extract,
                SourcePaths = new List<string> { path },
                DestinationPath = string.Empty
            };
            _queueService.Enqueue(job);
        }
        StatusText = $"{filePaths.Count}개 작업이 대기열에 추가되었습니다.";
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
