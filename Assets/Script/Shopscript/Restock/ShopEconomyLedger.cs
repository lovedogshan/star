using System;
using System.Collections.Generic;

public enum ShopEconomyEventKind { PlayerPurchase, PlayerSale, NpcSupply }

public struct ShopEconomySnapshot
{
    public long PlayerPurchases;
    public long PlayerSales;
    public long NpcSupply;
}

// 统计使用滚动时间窗口；会话内处理过的交付 ID 保留用于防止重复登记。
public sealed class ShopEconomyLedger
{
    private struct Entry
    {
        public string ItemId;
        public int Quantity;
        public double Time;
        public ShopEconomyEventKind Kind;
    }

    private readonly HashSet<string> processed = new HashSet<string>();
    private readonly Queue<Entry> entries = new Queue<Entry>();
    private double lastTime;
    public double RetentionSeconds { get; private set; } = 3600;

    public bool HasProcessed(string id) => !string.IsNullOrEmpty(id) && processed.Contains(id);

    public void SetRetention(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds <= 0) return;
        RetentionSeconds = seconds;
    }

    public bool Record(string id, string itemId, int quantity, ShopEconomyEventKind kind, double time)
    {
        if (!CanRecord(id, itemId, quantity, time)) return false;
        processed.Add(id);
        lastTime = time;
        entries.Enqueue(new Entry { ItemId = itemId, Quantity = quantity, Kind = kind, Time = time });
        Prune(time);
        return true;
    }

    public bool CanRecord(string id, string itemId, int quantity, double time)
        => !string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(itemId) && quantity > 0 &&
            !double.IsNaN(time) && !double.IsInfinity(time) && time >= lastTime && !processed.Contains(id);

    public ShopEconomySnapshot Snapshot(string itemId, double time, double windowSeconds)
    {
        var result = new ShopEconomySnapshot();
        if (double.IsNaN(time) || double.IsInfinity(time) || double.IsNaN(windowSeconds) || windowSeconds <= 0) return result;
        Prune(time);
        double start = time - Math.Min(windowSeconds, RetentionSeconds);
        foreach (var entry in entries)
        {
            if (entry.ItemId != itemId || entry.Time < start || entry.Time > time) continue;
            if (entry.Kind == ShopEconomyEventKind.PlayerPurchase) result.PlayerPurchases += entry.Quantity;
            else if (entry.Kind == ShopEconomyEventKind.PlayerSale) result.PlayerSales += entry.Quantity;
            else if (entry.Kind == ShopEconomyEventKind.NpcSupply) result.NpcSupply += entry.Quantity;
        }
        return result;
    }

    private void Prune(double time)
    {
        while (entries.Count > 0 && entries.Peek().Time < time - RetentionSeconds) entries.Dequeue();
    }
}
