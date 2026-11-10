using Microsoft.Win32;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;

namespace EoingZip;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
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

    // TODO: 더블클릭, 우클릭 메뉴 연동, 작업 대기열 UI, 스마트 해제, 프리셋 선택 등 순차 구현
}
