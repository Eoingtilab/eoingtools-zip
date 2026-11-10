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
        "NalaSectionTitle", "NalaFieldLabel", "NalaSecondaryButtonStyle", "NalaStatusBadge",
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
