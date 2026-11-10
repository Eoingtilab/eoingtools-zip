using System;
using System.Linq;
using System.Windows;
using EoingZip.Services;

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

        // 자체 진단 모드: 창을 띄우지 않고 공통 테마와 핵심 경로를 검증한다.
        if (e.Args.Any(a => string.Equals(a, "--selftest", StringComparison.OrdinalIgnoreCase)))
        {
            var report = SelfTest.RunThemeCheck();
            var path = SelfTest.WriteReport(report, "eoingzip-selftest.txt");
            Console.WriteLine(report);
            Console.WriteLine("SELFTEST_REPORT=" + path);
            Shutdown(0);
            return;
        }

        // 엔진 자체 진단 모드: 7z.dll 직접 호출이 실제로 동작하는지 확인한다.
        if (e.Args.Any(a => string.Equals(a, "--selftest-engine", StringComparison.OrdinalIgnoreCase)))
        {
            var work = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "eoingzip-engine-selftest");
            var report = EngineSelfTest.Run(work);
            var path = SelfTest.WriteReport(report, "eoingzip-engine-selftest.txt");
            Console.WriteLine(report);
            Console.WriteLine("ENGINE_SELFTEST_REPORT=" + path);
            Shutdown(0);
            return;
        }

        // 처리되지 않은 예외 (파일로만 기록, 외부 전송 없음)
        AppDomain.CurrentDomain.UnhandledException += (s, ex) =>
        {
            try
            {
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "EoingTools", "EoingZip", "error.log"),
                    DateTime.Now.ToString("s") + " " + ex.ExceptionObject + Environment.NewLine);
            }
            catch
            {
                // 로그 기록 실패는 무시
            }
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

        // 시작 화면
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }
}
