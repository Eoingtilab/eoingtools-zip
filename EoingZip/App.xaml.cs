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
    private ShellRequest? _pendingShellRequest;

    /// <summary>탐색기 컨텍스트 메뉴가 전달한 요청. 창이 열리면 적용한다.</summary>
    public ShellRequest? PendingShellRequest => _pendingShellRequest;

    private static string? ExtractRequestPath(string argument)
    {
        const string marker = "--shell-request";
        var index = argument.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index < 0) return null;

        var rest = argument.Substring(index + marker.Length).Trim().Trim('"');
        return string.IsNullOrEmpty(rest) ? null : rest;
    }

    private static ShellRequest? ReadShellRequest(string? requestPath)
    {
        if (string.IsNullOrEmpty(requestPath) || !System.IO.File.Exists(requestPath))
            return null;

        try
        {
            var lines = System.IO.File.ReadAllLines(requestPath);
            if (lines.Length == 0) return null;

            var mode = lines[0].Trim();
            var paths = lines.Skip(1).Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim()).ToList();
            if (paths.Count == 0) return null;

            return new ShellRequest(mode, paths);
        }
        catch
        {
            return null;
        }
        finally
        {
            try { System.IO.File.Delete(requestPath); } catch { /* 무시 */ }
        }
    }
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 탐색기 컨텍스트 메뉴에서 전달된 요청 처리
        var shellRequest = e.Args.FirstOrDefault(a => a.StartsWith("--shell-request", StringComparison.OrdinalIgnoreCase));
        if (shellRequest != null)
        {
            var requestPath = ExtractRequestPath(shellRequest);
            var request = ReadShellRequest(requestPath);
            if (request != null)
            {
                _pendingShellRequest = request;
            }
        }

        // 엔진 자체 진단 모드: 네이티브 어댑터로 실제 해제를 수행하고 결과를 출력한다.
        var extractIndex = Array.FindIndex(e.Args, a =>
            string.Equals(a, "--selftest-extract", StringComparison.OrdinalIgnoreCase));
        if (extractIndex >= 0 && e.Args.Length > extractIndex + 2)
        {
            var report = EngineSelfTest.RunExtract(e.Args[extractIndex + 1], e.Args[extractIndex + 2]);
            var reportPath = SelfTest.WriteReport(report, "eoingzip-extract-selftest.txt");
            Console.WriteLine(report);
            Console.WriteLine("EXTRACT_SELFTEST_REPORT=" + reportPath);
            Shutdown(report.Contains("RESULT=PASS", StringComparison.Ordinal) ? 0 : 1);
            return;
        }

        // 창 로드 진단 모드: MainWindow를 실제로 만들어 리소스를 확인한다.
        if (e.Args.Any(a => string.Equals(a, "--selftest-window", StringComparison.OrdinalIgnoreCase)))
        {
            var report = SelfTest.RunWindowCheck();
            var reportPath = SelfTest.WriteReport(report, "eoingzip-window-selftest.txt");
            Console.WriteLine(report);
            Console.WriteLine("WINDOW_SELFTEST_REPORT=" + reportPath);
            Shutdown(report.Contains("RESULT=PASS", StringComparison.Ordinal) ? 0 : 1);
            return;
        }

        // 입력 경로 진단 모드: 탐색기 메뉴가 넘긴 경로가 올바른 작업으로 바뀌는지 확인한다.
        if (e.Args.Any(a => string.Equals(a, "--selftest-inputs", StringComparison.OrdinalIgnoreCase)))
        {
            var report = SelfTest.RunInputCheck();
            var reportPath = SelfTest.WriteReport(report, "eoingzip-input-selftest.txt");
            Console.WriteLine(report);
            Console.WriteLine("INPUT_SELFTEST_REPORT=" + reportPath);
            Shutdown(report.Contains("RESULT=PASS", StringComparison.Ordinal) ? 0 : 1);
            return;
        }

        // 트리 진단 모드: 실제로 창을 띄워 보고 리소스가 비는 요소를 찾는다.
        if (e.Args.Any(a => string.Equals(a, "--selftest-tree", StringComparison.OrdinalIgnoreCase)))
        {
            var report = SelfTest.RunTreeCheck();
            var reportPath = SelfTest.WriteReport(report, "eoingzip-tree-selftest.txt");
            Console.WriteLine(report);
            Console.WriteLine("TREE_SELFTEST_REPORT=" + reportPath);
            Shutdown(report.Contains("RESULT=PASS", StringComparison.Ordinal) ? 0 : 1);
            return;
        }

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

            // 진단 정보를 남겨야 같은 오류를 다시 고칠 수 있다.
            var detail = ex.Exception.ToString();
            try
            {
                System.IO.Directory.CreateDirectory(
                    System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "EoingTools", "EoingZip"));
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "EoingTools", "EoingZip", "error.log"),
                    DateTime.Now.ToString("s") + Environment.NewLine + detail + Environment.NewLine);
            }
            catch
            {
                // 로그 기록 실패는 무시
            }

            MessageBox.Show(
                $"예기치 않은 오류가 발생했습니다.\n\n{ex.Exception.Message}\n\n{ex.Exception.GetType().FullName}",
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
