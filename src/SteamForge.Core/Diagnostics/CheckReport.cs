using SteamForge.Core.Localization;

namespace SteamForge.Core.Diagnostics;

public enum CheckLevel { Ok, Info, Warning, Error }

/// <summary>What the repair of a problem would do. Nothing is repaired that was switched off on purpose.</summary>
public enum RepairKind { None, FilePermissions, IpcServer, Tunnel, Account }

/// <param name="Target">What the repair works on: a file or the id of an account.</param>
public sealed record CheckResult(CheckLevel Level, string Area, string Text, string? Advice = null, RepairKind Repair = RepairKind.None, string Target = "");

public sealed record CheckReport(IReadOnlyList<CheckResult> Results, DateTimeOffset At, IReadOnlyList<string>? Repaired = null)
{
    public int Errors => Results.Count(r => r.Level == CheckLevel.Error);
    public int Warnings => Results.Count(r => r.Level == CheckLevel.Warning);
    public bool HasErrors => Errors > 0;
    public bool CanRepair => Results.Any(r => r.Repair != RepairKind.None);

    public string Summary => (Errors, Warnings) switch
    {
        (0, 0) => "Hata denetimi: sorun yok.",
        (0, var w) => $"Hata denetimi: {w} uyarı.",
        (var e, 0) => $"Hata denetimi: {e} hata.",
        var (e, w) => $"Hata denetimi: {e} hata, {w} uyarı.",
    };

    /// <summary>The report as text in the present language, with the worst first.</summary>
    public string Describe()
    {
        var lines = new List<string> { L.T(Summary) };
        lines.AddRange((Repaired ?? []).Select(r => "🔧 " + L.T(r)));
        foreach (var r in Results.OrderByDescending(r => r.Level))
        {
            lines.Add($"{Sign(r.Level)} {L.T(r.Area)}: {L.T(r.Text)}");
            if (r.Advice is { } advice) lines.Add($"   → {L.T(advice)}");
        }
        return string.Join('\n', lines);
    }

    private static string Sign(CheckLevel level) => level switch
    {
        CheckLevel.Error => "❌", CheckLevel.Warning => "⚠️", CheckLevel.Info => "ℹ️", _ => "✅",
    };
}
