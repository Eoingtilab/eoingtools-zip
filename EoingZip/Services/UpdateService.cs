using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NalaApps.Updater;

namespace EoingZip.Services;

/// <summary>
/// 업데이트 실행부.
/// 공통 SDK(NalaApps.Updater)의 계약을 그대로 사용한다.
///   UpdateEvaluator   - 버전/채널 판정
///   UpdateDownloader  - 다운로드 + SHA-256 검증
///   UpdateBackupManager - 기존 버전 백업
///   UpdatePlanStore   - 적용 계획 저장
///   UpdatePackageVerifier - 무결성 검증
///
/// 서버 계약은 어잉PDF와 동일하게 GitHub 공개 배포 저장소의 매니페스트를 사용한다.
/// (https://raw.githubusercontent.com/Eoingtilab/nalapps-releases/main/products/eoingzip/latest.json)
/// 실제 서버 연결이 없으면 '업데이트 서버에 연결할 수 없습니다'로 구분해 표시한다.
/// </summary>
internal sealed class UpdateService
{
    private const string ProductId = "eoingzip";
    private const string Channel = "stable";

    private readonly HttpClient _http;
    private readonly UpdateBackupManager _backupManager;
    private readonly string _planPath;

    public UpdateService(HttpClient http, string dataDirectory)
    {
        _http = http;
        _backupManager = new UpdateBackupManager(Path.Combine(dataDirectory, "backups"));
        _planPath = Path.Combine(dataDirectory, "update-plan.json");
    }

    /// <summary>업데이트 매니페스트 주소. 서버가 없으면 이 호출은 실패한다.</summary>
    public static Uri ManifestUri => new(
        $"https://raw.githubusercontent.com/Eoingtilab/nalapps-releases/main/products/{ProductId}/latest.json");

    public static string CurrentProductVersion =>
        typeof(UpdateService).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    public string CurrentVersion => CurrentProductVersion;

    /// <summary>매니페스트를 읽고 새 버전이 있는지 판정합니다.</summary>
    public async Task<UpdateCheckResult> CheckAsync(CancellationToken ct)
    {
        try
        {
            using var response = await _http.GetAsync(ManifestUri, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return UpdateCheckResult.Failure(
                    $"업데이트 서버에 연결할 수 없습니다 (HTTP {(int)response.StatusCode}).");
            }

            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var manifest = ParseManifest(json);
            if (manifest == null)
                return UpdateCheckResult.Failure("업데이트 정보를 해석할 수 없습니다.");

            manifest.Validate();

            var decision = UpdateEvaluator.Evaluate(ProductId, CurrentVersion, Channel, manifest);
            return new UpdateCheckResult
            {
                Available = decision.UpdateAvailable,
                Manifest = manifest,
                Reason = decision.Reason,
                CurrentVersionText = CurrentVersion,
                Failed = false
            };
        }
        catch (TaskCanceledException)
        {
            return UpdateCheckResult.Failure("업데이트 확인이 취소되었습니다.");
        }
        catch (HttpRequestException ex)
        {
            return UpdateCheckResult.Failure($"업데이트 서버에 연결할 수 없습니다: {ex.Message}");
        }
        catch (Exception ex)
        {
            return UpdateCheckResult.Failure($"업데이트 확인에 실패했습니다: {ex.Message}");
        }
    }

    private static UpdateManifest? ParseManifest(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        string? GetString(string name) =>
            root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;

        var uriText = GetString("download_url") ?? GetString("downloadUri");
        if (string.IsNullOrWhiteSpace(uriText)) return null;

        return new UpdateManifest
        {
            ProductId = GetString("product_id") ?? GetString("productId") ?? ProductId,
            Version = GetString("version") ?? CurrentProductVersion,
            Channel = GetString("channel") ?? Channel,
            DownloadUri = new Uri(uriText, UriKind.Absolute),
            Sha256 = GetString("sha256") ?? string.Empty,
            AssetType = GetString("asset_type") == "zip" ? UpdateAssetType.Zip : UpdateAssetType.SingleExe,
            Required = root.TryGetProperty("required", out var required) && required.ValueKind == JsonValueKind.True,
            ReleaseNotes = GetString("release_notes") ?? GetString("notes")
        };
    }

    /// <summary>
    /// 새 버전을 다운로드하고 검증한 뒤 적용 계획을 준비합니다.
    /// 실제 설치(파일 교체)는 사용자가 작업 중이 아닐 때만 수행합니다.
    /// </summary>
    public async Task<UpdatePreparationResult> PrepareAsync(UpdateManifest manifest, CancellationToken ct)
    {
        var staging = Path.Combine(Path.GetDirectoryName(_planPath) ?? _planPath, "staging");
        Directory.CreateDirectory(staging);

        var downloader = new UpdateDownloader(_http);
        var packagePath = await downloader.DownloadVerifiedAsync(manifest, staging, ct).ConfigureAwait(false);

        var backup = await _backupManager.CreateFileBackupAsync(
            ProductId, CurrentVersion, packagePath, ct).ConfigureAwait(false);

        var plan = new UpdateApplyPlan
        {
            ProductId = ProductId,
            FromVersion = CurrentVersion,
            ToVersion = manifest.Version,
            TargetPath = Environment.ProcessPath ?? string.Empty,
            StagedPackagePath = packagePath,
            StagedPackageSha256 = manifest.Sha256,
            Backup = backup
        };

        UpdatePlanStore.SaveApplyPlan(_planPath, plan);

        return new UpdatePreparationResult
        {
            Prepared = true,
            Plan = plan,
            PackagePath = packagePath
        };
    }

    /// <summary>저장된 적용 계획을 읽습니다.</summary>
    public UpdateApplyPlan? LoadPlan() => UpdatePlanStore.LoadApplyPlan(_planPath);

    /// <summary>백업을 검증하고 롤백합니다.</summary>
    public async Task<bool> RollbackAsync(CancellationToken ct)
    {
        var plan = LoadPlan();
        if (plan == null) return false;

        await _backupManager.VerifyBackupAsync(plan.Backup, ct).ConfigureAwait(false);

        if (File.Exists(plan.TargetPath) && File.Exists(plan.Backup.BackupPath))
        {
            File.Copy(plan.Backup.BackupPath, plan.TargetPath, overwrite: true);
        }

        return true;
    }
}

/// <summary>업데이트 확인 결과.</summary>
internal sealed class UpdateCheckResult
{
    public bool Available { get; init; }
    public bool Failed { get; init; }
    public string Reason { get; init; } = string.Empty;
    public string CurrentVersionText { get; init; } = string.Empty;
    public UpdateManifest? Manifest { get; init; }

    public static UpdateCheckResult Failure(string message) => new()
    {
        Failed = true,
        Reason = message
    };
}

/// <summary>업데이트 준비 결과.</summary>
internal sealed class UpdatePreparationResult
{
    public bool Prepared { get; init; }
    public string PackagePath { get; init; } = string.Empty;
    public UpdateApplyPlan? Plan { get; init; }
}
