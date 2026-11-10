using System;
using System.Windows;

namespace EoingZip;

/// <summary>
/// 어잉집 애플리케이션 진입점.
/// 로컬 우선, 무광고, 무회원가입 정책을 준수합니다.
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 처리되지 않은 예외 로그 (파일로만 저장, 외부로 전송하지 않음)
        AppDomain.CurrentDomain.UnhandledException += (s, ex) =>
        {
            // TODO: 로컬 로그 파일 저장
        };

        DispatcherUnhandledException += (s, ex) =>
        {
            ex.Handled = true;
            MessageBox.Show(
                $"예기치 않은 오류가 발생했습니다.\n\n{ex.Exception.Message}",
                "어잉집 오류",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        };
    }
}
