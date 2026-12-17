using Fx3uMonitor.Communication;
using Fx3uMonitor.MechatronicsQ2;

namespace Fx3uMonitor.Vision;

/// <summary>
/// 入料槽工件種類（對應視覺辨識類別與燈號）。
/// </summary>
public enum FeedingWorkpieceKind
{
    Yellow, // 黃色工件（亮黃燈 Y16）
    Silver  // 銀色工件（亮紅燈 Y15）
}

/// <summary>
/// 入料槽內的單一工件項目。
/// </summary>
public sealed record FeedingChuteItem(
    int SequenceId,
    FeedingWorkpieceKind Kind,
    string Source,
    DateTimeOffset AddedAt);

/// <summary>
/// 管理入料槽工件佇列，支援手動投入、視覺自動入料與出料至模擬/實體 PLC。
/// </summary>
public sealed class FeedingChuteManager
{
    private readonly object _syncLock = new();
    private readonly List<FeedingChuteItem> _items = [];
    private int _nextSequenceId = 1;

    public FeedingChuteManager(int maxCapacity = 8)
    {
        if (maxCapacity is < 1 or > 32)
        {
            throw new ArgumentOutOfRangeException(nameof(maxCapacity), "入料槽容量必須介於 1 到 32 之間。");
        }

        MaxCapacity = maxCapacity;
    }

    public int MaxCapacity { get; }

    public event Action? ChuteChanged;

    public int Count
    {
        get { lock (_syncLock) return _items.Count; }
    }

    public bool IsFull
    {
        get { lock (_syncLock) return _items.Count >= MaxCapacity; }
    }

    public bool IsEmpty
    {
        get { lock (_syncLock) return _items.Count == 0; }
    }

    public IReadOnlyList<FeedingChuteItem> GetItems()
    {
        lock (_syncLock)
        {
            return _items.ToList();
        }
    }

    public bool TryAddWorkpiece(
        FeedingWorkpieceKind kind,
        string source,
        out FeedingChuteItem? addedItem,
        out string message)
    {
        lock (_syncLock)
        {
            if (_items.Count >= MaxCapacity)
            {
                addedItem = null;
                message = $"入料槽已滿（上限 {MaxCapacity} 件），無法再加入工件。";
                return false;
            }

            addedItem = new FeedingChuteItem(
                _nextSequenceId++,
                kind,
                string.IsNullOrWhiteSpace(source) ? "手動" : source.Trim(),
                DateTimeOffset.Now);

            _items.Add(addedItem);
            message = $"已加入 #{addedItem.SequenceId} {FormatKindName(kind)} 到入料槽（目前 {_items.Count}/{MaxCapacity} 件）。";
        }

        ChuteChanged?.Invoke();
        return true;
    }

    public bool TryAddFromVisionLabel(
        string? label,
        out FeedingChuteItem? addedItem,
        out string message)
    {
        if (string.Equals(label, "111", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(label, "Yellow", StringComparison.OrdinalIgnoreCase))
        {
            return TryAddWorkpiece(FeedingWorkpieceKind.Yellow, $"視覺辨識 ({label})", out addedItem, out message);
        }

        if (string.Equals(label, "222", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(label, "Silver", StringComparison.OrdinalIgnoreCase))
        {
            return TryAddWorkpiece(FeedingWorkpieceKind.Silver, $"視覺辨識 ({label})", out addedItem, out message);
        }

        addedItem = null;
        message = $"類別 \"{label ?? "000"}\" 不屬於可入料工件。";
        return false;
    }

    /// <summary>
    /// 從入料槽前端取出下一件工件進行進料，並同步更新虛擬/模擬 PLC 的感測器狀態。
    /// </summary>
    public bool TryFeedNext(MockFx3uClient? virtualClient, out FeedingChuteItem? fedItem, out string message)
    {
        lock (_syncLock)
        {
            if (_items.Count == 0)
            {
                fedItem = null;
                message = "入料槽目前為空，無工件可進料。";
                return false;
            }

            fedItem = _items[0];
            _items.RemoveAt(0);
            message = $"已從入料槽進料 #{fedItem.SequenceId} {FormatKindName(fedItem.Kind)}（剩餘 {_items.Count}/{MaxCapacity} 件）。";
        }

        if (virtualClient is not null)
        {
            Q2WorkpieceKind mappedKind = fedItem.Kind == FeedingWorkpieceKind.Yellow
                ? Q2WorkpieceKind.RedUpright
                : Q2WorkpieceKind.Black;
            virtualClient.InjectWorkpiece(mappedKind);
        }

        ChuteChanged?.Invoke();
        return true;
    }

    public void Clear()
    {
        lock (_syncLock)
        {
            if (_items.Count == 0)
            {
                return;
            }

            _items.Clear();
        }

        ChuteChanged?.Invoke();
    }

    public static string FormatKindName(FeedingWorkpieceKind kind) => kind switch
    {
        FeedingWorkpieceKind.Yellow => "111 / 黃燈工件 (Yellow)",
        FeedingWorkpieceKind.Silver => "222 / 紅燈工件 (Silver)",
        _ => kind.ToString()
    };
}
