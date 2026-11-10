using System;
using System.Collections.Generic;
using System.Linq;
using EoingZip.Models;

namespace EoingZip.Services;

/// <summary>
/// EZ-C01: 스마트 해제 출력 계획기.
/// 압축 파일의 내부 구조를 분석하여, 출력 위치를 사전에 설명합니다.
/// 폴더 구조 보존을 기본으로 하며, 기존 폴더에 조용히 병합하거나 임의로 덮어쓰지 않습니다.
/// </summary>
public class SmartExtractPlanner
{
    public ExtractPlan Plan(string destinationFolder, List<ArchiveItem> items)
    {
        var plan = new ExtractPlan
        {
            DestinationFolder = destinationFolder,
            Items = items,
            HasSingleTopLevelFolder = HasSingleTopLevelFolder(items),
            HasMixedTopLevel = HasMixedTopLevel(items),
            HasDuplicateNames = HasDuplicateNames(items)
        };

        // 최상위 폴더가 하나만 있으면 그 폴더 아래로 출력
        if (plan.HasSingleTopLevelFolder)
        {
            var topFolder = items
                .Where(i => !i.IsDirectory)
                .Select(i => GetTopLevelFolder(i.FullPath))
                .Distinct()
                .FirstOrDefault();

            if (!string.IsNullOrEmpty(topFolder))
            {
                plan.SuggestedOutputFolder = System.IO.Path.Combine(destinationFolder, topFolder);
                plan.Description = $"압축 파일의 최상위 폴더 '{topFolder}' 아래로 압축을 풉니다.";
            }
        }
        else if (plan.HasMixedTopLevel)
        {
            // 여러 최상위 폴더가 섞여 있으면, 각각 별도 폴더로 생성
            plan.SuggestedOutputFolder = destinationFolder;
            plan.Description = "여러 최상위 항목이 있으므로, 각각의 항목 그대로 저장 위치에 풉니다.";
            plan.WillCreateSubfolders = true;
        }
        else
        {
            // 최상위 폴더가 없으면 (파일만 있는 경우), destination에 직접 출력
            plan.SuggestedOutputFolder = destinationFolder;
            plan.Description = "압축 파일의 파일을 저장 위치에 직접 풉니다.";
        }

        return plan;
    }

    private static bool HasSingleTopLevelFolder(List<ArchiveItem> items)
    {
        var topFolders = items
            .Where(i => !i.IsDirectory)
            .Select(i => GetTopLevelFolder(i.FullPath))
            .Where(f => !string.IsNullOrEmpty(f))
            .Distinct()
            .ToList();

        return topFolders.Count == 1;
    }

    private static bool HasMixedTopLevel(List<ArchiveItem> items)
    {
        var topFolders = items
            .Where(i => !i.IsDirectory)
            .Select(i => GetTopLevelFolder(i.FullPath))
            .Where(f => !string.IsNullOrEmpty(f))
            .Distinct()
            .ToList();

        return topFolders.Count > 1;
    }

    private static bool HasDuplicateNames(List<ArchiveItem> items)
    {
        var names = items.Where(i => !i.IsDirectory).Select(i => System.IO.Path.GetFileName(i.FullPath));
        return names.GroupBy(n => n).Any(g => g.Count() > 1);
    }

    private static string? GetTopLevelFolder(string path)
    {
        var normalized = path.Replace('\\', '/');
        var slashIndex = normalized.IndexOf('/');
        if (slashIndex < 0) return null;
        return normalized.Substring(0, slashIndex);
    }
}

public class ExtractPlan
{
    public string DestinationFolder { get; set; } = string.Empty;
    public string SuggestedOutputFolder { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public List<ArchiveItem> Items { get; set; } = new();
    public bool HasSingleTopLevelFolder { get; set; }
    public bool HasMixedTopLevel { get; set; }
    public bool HasDuplicateNames { get; set; }
    public bool WillCreateSubfolders { get; set; }
}
