using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using EoingZip.Models;

namespace EoingZip;

public partial class MainWindow : Window
{
    private readonly CancellationTokenSource _cts = new();

    public MainWindow()
    {
        InitializeComponent();

        // 탐색기 우클릭 메뉴 등 명령줄로 전달된 파일/폴더 처리
        var args = Environment.GetCommandLineArgs();
        if (args.Length > 1)
        {
            var items = args.Skip(1).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
            var validItems = new List<string>();

            foreach (var item in items)
            {
                try
                {
                    if (Directory.Exists(item))
                    {
                        validItems.Add(item);
                    }
                    else if (File.Exists(item))
                    {
                        validItems.Add(item);
                    }
                    else
                    {
                        // 없는 경로는 명확한 오류 안내를 위해 스킵 (추후 상태 표시로 처리)
                        continue;
                    }
                }
                catch
                {
                    continue;
                }
            }

            if (validItems.Count > 0)
            {
                var vm = (ViewModels.MainViewModel)DataContext;
                vm.AddFiles(validItems);
            }
        }
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            var files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files != null && files.Length > 0)
            {
                var vm = (ViewModels.MainViewModel)DataContext;
                vm.AddFiles(new List<string>(files));
            }
        }
    }

    private void OnAddFilesClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Multiselect = true,
            Title = "압축/해제할 파일을 선택하세요",
            Filter = "모든 파일|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            var vm = (ViewModels.MainViewModel)DataContext;
            vm.AddFiles(new List<string>(dlg.FileNames));
        }
    }

    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        var vm = (ViewModels.MainViewModel)DataContext;
        vm.Password = PasswordBox.Password;
    }

    private void OnChangeDestinationClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "저장할 폴더를 선택하세요 (폴더 내 임의 파일 선택)",
            Filter = "모든 파일|*.*",
            CheckFileExists = true
        };
        if (dlg.ShowDialog() == true)
        {
            var folder = System.IO.Path.GetDirectoryName(dlg.FileName);
            if (!string.IsNullOrEmpty(folder))
            {
                var vm = (ViewModels.MainViewModel)DataContext;
                vm.DestinationFolder = folder;
            }
        }
    }

    private async void OnExecuteClick(object sender, RoutedEventArgs e)
    {
        var vm = (ViewModels.MainViewModel)DataContext;

        foreach (var job in vm.Jobs)
        {
            if (job.Status == JobStatus.Pending)
            {
                await vm.ExecuteJobAsync(job, _cts.Token);
            }
        }
    }

    private void OnCancelJobClick(object sender, RoutedEventArgs e)
    {
        if (e.Source is Button btn && btn.CommandParameter is string idStr &&
            Guid.TryParse(idStr, out var jobId))
        {
            var vm = (ViewModels.MainViewModel)DataContext;
            vm.CancelJob(jobId);
        }
    }

    private void OnRetryJobClick(object sender, RoutedEventArgs e)
    {
        if (e.Source is Button btn && btn.CommandParameter is string idStr &&
            Guid.TryParse(idStr, out var jobId))
        {
            var vm = (ViewModels.MainViewModel)DataContext;
            vm.RetryJob(jobId);
        }
    }

    private void OnOpenResultFolderClick(object sender, RoutedEventArgs e)
    {
        if (e.Source is Button btn && btn.CommandParameter is string idStr &&
            Guid.TryParse(idStr, out var jobId))
        {
            var vm = (ViewModels.MainViewModel)DataContext;
            var job = vm.Jobs.FirstOrDefault(j => j.Id == jobId);
            if (job != null)
                vm.OpenResultFolder(job);
        }
    }

    private void OnCopyResultPathClick(object sender, RoutedEventArgs e)
    {
        if (e.Source is Button btn && btn.CommandParameter is string idStr &&
            Guid.TryParse(idStr, out var jobId))
        {
            var vm = (ViewModels.MainViewModel)DataContext;
            var job = vm.Jobs.FirstOrDefault(j => j.Id == jobId);
            if (job != null)
                vm.CopyResultPath(job);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _cts.Cancel();
        base.OnClosed(e);
    }
}
