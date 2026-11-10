namespace EoingZip.Services;

/// <summary>
/// EZ-C08: 받는 사람 기준 압축 프리셋.
/// 호환성 문제를 보내기 전에 안내합니다.
/// </summary>
public class PresetService
{
    public List<CompressionPreset> Presets { get; } = new()
    {
        new CompressionPreset
        {
            Id = "general",
            Name = "일반 전달",
            Description = "광범위하게 호환되는 ZIP 설정을 사용합니다.",
            Format = "zip",
            Encryption = false,
            SplitArchive = false,
            NonStandard = false,
            Note = "대부분의 프로그램에서 열 수 있습니다."
        },
        new CompressionPreset
        {
            Id = "protected",
            Name = "암호로 보호",
            Description = "암호화 방식을 설명하고, 파일명 노출 여부와 수신자 필요 프로그램을 안내합니다.",
            Format = "zip",
            Encryption = true,
            SplitArchive = false,
            NonStandard = false,
            Note = "수신자가 암호를 알고 있어야 열 수 있습니다. Windows 기본 압축 해제는 암호화 ZIP을 지원하지 않을 수 있습니다."
        },
        new CompressionPreset
        {
            Id = "size",
            Name = "용량 우선",
            Description = "시간이 늘어날 수 있고, 다른 프로그램과의 호환성이 달라질 수 있습니다.",
            Format = "7z",
            Encryption = false,
            SplitArchive = false,
            NonStandard = true,
            Note = "압축률은 높지만 일부 구버전 프로그램에서는 열리지 않을 수 있습니다."
        }
    };
}

public class CompressionPreset
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Format { get; set; } = string.Empty;
    public bool Encryption { get; set; }
    public bool SplitArchive { get; set; }
    public bool NonStandard { get; set; }
    public string Note { get; set; } = string.Empty;
}
