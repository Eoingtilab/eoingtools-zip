using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;

namespace EoingZip;

/// <summary>
/// 어잉집 자체 진단.
/// 공통 테마 로딩과 핵심 서비스 경로가 실제로 동작하는지 실행 환경에서 확인한다.
/// </summary>
public static class SelfTest
{
    /// <summary>
    /// 화면에서 실제로 사용하는 공통 리소스 키 목록.
    /// 하나라도 없으면 해당 화면이 XAML 파싱 단계에서 실패한다.
    /// </summary>
    private static readonly string[] RequiredThemeKeys =
    {
        // 공통 브러시
        "NalaApps.Brush.Primary", "NalaApps.Brush.PrimaryGradient", "NalaApps.Brush.AppBackground",
        "NalaApps.Brush.AppBackgroundGradient", "NalaApps.Brush.BrandSoftGradient",
        "NalaApps.Brush.ElevatedSurfaceGradient", "NalaApps.Brush.ControlGradient",
        "NalaApps.Brush.Surface", "NalaApps.Brush.SurfaceSoft", "NalaApps.Brush.TextStrong",
        "NalaApps.Brush.Text", "NalaApps.Brush.TextMuted", "NalaApps.Brush.Border",
        "NalaApps.Brush.BorderStrong", "NalaApps.Brush.Success", "NalaApps.Brush.Danger",
        "NalaApps.Brush.Focus", "NalaApps.Brush.OnPrimary",
        // 공통 효과
        "NalaApps.Effect.PanelShadow", "NalaApps.Effect.ItemShadow", "NalaApps.Effect.ControlShadow",
        "NalaApps.Effect.ButtonShadow", "NalaApps.Effect.HeroShadow", "NalaApps.Effect.ActionBarShadow",
        // 공통 컴포넌트 스타일
        "NalaApps.AppRoot", "NalaApps.Sidebar", "NalaApps.WorkspaceCard", "NalaApps.ContextCard",
        "NalaApps.HeroCard", "NalaApps.FileCard", "NalaApps.Toolbar", "NalaApps.DropZone",
        "NalaApps.PreviewSurface", "NalaApps.ActionBar", "NalaApps.Divider",
        "NalaApps.PrimaryButton", "NalaApps.SecondaryButton", "NalaApps.TextBox",
        "NalaApps.SidebarNavButton", "NalaApps.SidebarNavButtonSelected",
        "NalaApps.StepBadge", "NalaApps.StepNumberText", "NalaApps.StepTitle", "NalaApps.StepDescription",
        "NalaApps.StatusPill", "NalaApps.InfoPill",
        // 공통 텍스트 스타일
        "NalaApps.PageTitle", "NalaApps.SectionTitle", "NalaApps.BodyText", "NalaApps.CaptionText",
        "NalaApps.EyebrowText", "NalaApps.IconGlyph",
        // 공통 레거시 스타일
        "NalaCard", "NalaButtonBase", "NalaDialogCard", "NalaDialogTitle", "NalaDialogDescription",
        "NalaSectionTitle", "EoingZip.FieldLabel", "NalaSecondaryButtonStyle", "NalaStatusBadge",
        "NalaSuccessBadge", "NalaWarningBadge", "NalaDangerBadge", "NalaDivider", "NalaHelpText",
        "NalaEmptyStateTitle", "NalaEmptyStateDescription",
        // 폰트
        "NalaApps.FontFamily", "NalaFontFamily"
    };

    /// <summary>
    /// 공통 테마가 실제로 로드되고 화면이 요구하는 키가 모두 존재하는지 확인합니다.
    /// </summary>
    public static string RunThemeCheck()
    {
        var lines = new List<string>();
        var missing = new List<string>();
        var failed = new List<string>();

        try
        {
            var themeUri = new Uri("pack://application:,,,/NalaApps.Wpf;component/Themes/NalaApps.All.xaml", UriKind.Absolute);
            var theme = new ResourceDictionary { Source = themeUri };
            Application.Current.Resources.MergedDictionaries.Add(theme);
            lines.Add("THEME_LOADED=True");
            lines.Add("THEME_MERGED_DICTIONARIES=" + Application.Current.Resources.MergedDictionaries.Count);
        }
        catch (Exception ex)
        {
            lines.Add("THEME_LOADED=False");
            lines.Add("THEME_ERROR=" + Flatten(ex));
            return string.Join("\n", lines);
        }

        foreach (var key in RequiredThemeKeys)
        {
            try
            {
                var value = Application.Current.Resources[key];
                if (value == null)
                {
                    missing.Add(key);
                }
            }
            catch (Exception ex)
            {
                failed.Add(key + " => " + Flatten(ex));
            }
        }

        lines.Add("REQUIRED_KEYS=" + RequiredThemeKeys.Length);
        lines.Add("MISSING_KEYS=" + missing.Count);
        lines.Add("FAILED_KEYS=" + failed.Count);
        foreach (var m in missing) lines.Add("MISSING: " + m);
        foreach (var f in failed) lines.Add("FAILED: " + f);

        lines.Add("SELF_TEST_RESULT=" + (missing.Count == 0 && failed.Count == 0 ? "PASS" : "FAIL"));
        return string.Join("\n", lines);
    }

    /// <summary>
    /// MainWindow를 실제로 만들어 리소스가 모두 해석되는지 확인합니다.
    /// </summary>
    public static string RunWindowCheck()
    {
        var lines = new List<string>();

        try
        {
            var window = new MainWindow();
            window.Measure(new System.Windows.Size(1100, 700));
            window.Arrange(new System.Windows.Rect(0, 0, 1100, 700));
            window.UpdateLayout();
            lines.Add("WINDOW_CREATED=True");
            lines.Add("RESULT=PASS");
        }
        catch (Exception ex)
        {
            lines.Add("EXCEPTION=" + ex.GetType().FullName);
            lines.Add("MESSAGE=" + ex.Message);
            lines.Add("STACK=" + ex.StackTrace);
            lines.Add("RESULT=FAIL");
        }

        return string.Join("\n", lines);
    }

    /// <summary>
    /// 실제 창을 띄워 예외가 재현되는 상황을 만들고,
    /// Foreground 가 UnsetValue 로 남는 요소를 찾아 원인을 특정합니다.
    /// </summary>
    public static string RunTreeCheck()
    {
        var lines = new List<string>();

        try
        {
            var window = new MainWindow();
            try
            {
                window.Show();
                window.Left = -32000;
                window.UpdateLayout();
                lines.Add("SHOW_OK=True");
            }
            catch (Exception ex)
            {
                lines.Add("SHOW_EXCEPTION=" + Flatten(ex));
            }

            var bad = 0;
            foreach (var element in EnumerateTree(window))
            {
                foreach (var property in CheckedProperties(element))
                {
                    string detail;
                    try
                    {
                        var value = element.GetValue(property);
                        if (value != DependencyProperty.UnsetValue) continue;
                        detail = "UNSET";
                    }
                    catch (Exception ex)
                    {
                        detail = "THROW " + ex.GetType().Name;
                    }

                    bad++;
                    if (bad <= 30)
                    {
                        lines.Add(detail + "|" + property.Name + "|" + element.GetType().FullName + "|" + Describe(element));
                    }
                }
            }

            lines.Add("BAD_COUNT=" + bad);
            lines.Add("RESULT=" + (bad == 0 ? "PASS" : "FAIL"));
        }
        catch (Exception ex)
        {
            lines.Add("EXCEPTION=" + Flatten(ex));
            lines.Add("RESULT=FAIL");
        }

        return string.Join("\n", lines);
    }

    /// <summary>
    /// 값이 비면 화면이 그려지지 않는 속성만 검사합니다.
    /// </summary>
    private static IEnumerable<DependencyProperty> CheckedProperties(DependencyObject element)
    {
        yield return System.Windows.Documents.TextElement.ForegroundProperty;
        yield return System.Windows.Documents.TextElement.BackgroundProperty;

        if (element is System.Windows.Controls.Control)
        {
            yield return System.Windows.Controls.Control.ForegroundProperty;
            yield return System.Windows.Controls.Control.BackgroundProperty;
        }
    }

    private static IEnumerable<DependencyObject> EnumerateTree(DependencyObject root)
    {
        var pending = new Stack<DependencyObject>();
        pending.Push(root);
        var seen = new HashSet<DependencyObject>();

        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!seen.Add(current)) continue;

            yield return current;

            var children = System.Windows.LogicalTreeHelper.GetChildren(current);
            foreach (var child in children)
            {
                if (child is DependencyObject dependency)
                {
                    pending.Push(dependency);
                }
            }
        }
    }

    private static string Describe(DependencyObject element)
    {
        if (element is FrameworkElement fe)
        {
            var style = fe.Style;
            var parts = new List<string>();
            parts.Add("name=" + fe.Name);
            if (element is System.Windows.Controls.TextBlock tb) parts.Add("text=" + tb.Text);
            if (style != null)
            {
                foreach (var setterBase in style.Setters)
                {
                    if (setterBase is Setter setter)
                    {
                        parts.Add("setter:" + setter.Property.Name + "=" + setter.Value);
                    }
                }
            }
            return string.Join(";", parts);
        }
        return "";
    }

    /// <summary>
    /// 명령줄로 전달된 경로가 올바른 작업으로 바뀐는지 확인합니다.
    /// 탐색기 컨텍스트 메뉴(레거시 쉘 동사)와 어댑터가 이 경로를 사용한다.
    /// </summary>
    public static string RunInputCheck()
    {
        var lines = new List<string>();
        var work = Path.Combine(Path.GetTempPath(), "eoingzip-input-selftest");
        var folder = Path.Combine(work, "자료 폴더");
        var archive = Path.Combine(work, "sample.zip");
        var plain = Path.Combine(work, "plain.txt");

        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(archive, "placeholder");
            File.WriteAllText(plain, "placeholder");

            var archiveRequest = MainWindow.ResolveCommandLineInput(new[] { archive });
            lines.Add("ARCHIVE_MODE=" + (archiveRequest?.Mode ?? "none"));
            lines.Add("ARCHIVE_TARGET=" + (archiveRequest?.Paths.FirstOrDefault() ?? ""));

            var folderRequest = MainWindow.ResolveCommandLineInput(new[] { folder });
            lines.Add("FOLDER_MODE=" + (folderRequest?.Mode ?? "none"));
            lines.Add("FOLDER_TARGET=" + (folderRequest?.Paths.FirstOrDefault() ?? ""));

            var plainRequest = MainWindow.ResolveCommandLineInput(new[] { plain });
            lines.Add("PLAIN_MODE=" + (plainRequest?.Mode ?? "none"));

            var emptyRequest = MainWindow.ResolveCommandLineInput(Array.Empty<string>());
            lines.Add("EMPTY_MODE=" + (emptyRequest?.Mode ?? "none"));

            var passed = archiveRequest != null && archiveRequest.IsExtract &&
                         archiveRequest.Paths.Contains(archive) &&
                         folderRequest != null && folderRequest.IsCompress &&
                         folderRequest.Paths.Contains(folder) &&
                         plainRequest != null && plainRequest.IsCompress &&
                         emptyRequest == null;

            lines.Add("RESULT=" + (passed ? "PASS" : "FAIL"));
        }
        catch (Exception ex)
        {
            lines.Add("EXCEPTION=" + Flatten(ex));
            lines.Add("RESULT=FAIL");
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { /* 무시 */ }
        }

        return string.Join("\n", lines);
    }

    public static string WriteReport(string content, string fileName)
    {
        var path = Path.Combine(Path.GetTempPath(), fileName);
        File.WriteAllText(path, content);
        return path;
    }

    private static string Flatten(Exception ex)
    {
        var parts = new List<string>();
        var current = ex;
        while (current != null)
        {
            parts.Add(current.GetType().Name + ": " + current.Message);
            current = current.InnerException;
        }
        return string.Join(" <= ", parts);
    }
}
