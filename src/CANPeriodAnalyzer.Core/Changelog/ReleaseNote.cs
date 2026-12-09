namespace CANPeriodAnalyzer.Core.Changelog;

/// <summary>变更履历中的一组条目（如「架构重构」「缺陷修复」）。</summary>
/// <param name="Title">分组标题，可带一个用于识别的图标前缀。</param>
/// <param name="Lines">该分组下的条目，一条一句话。</param>
public sealed record ReleaseNoteGroup(string Title, IReadOnlyList<string> Lines);

/// <summary>一个版本的变更履历。</summary>
public sealed record ReleaseNote(string Version, string Title, string Summary, IReadOnlyList<ReleaseNoteGroup> Groups);
