using System;
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent, RequireComponent(typeof(ShopTradeDepot))]
public sealed class ShopRestockController : MonoBehaviour
{
    public ShopRestockProfile profile;
    [Tooltip("可选组件，须实现 IShopRestockContextProvider")]
    public MonoBehaviour contextProviderComponent;
    [Tooltip("可选组件，须实现 IShopRestockDelivery；留空直接入商店库存")]
    public MonoBehaviour deliveryComponent;
    public string LastReason { get; private set; }
    public double GameTime => (clock ?? (clock = new ScaledShopRestockClock())).Now;

    private sealed class Schedule
    {
        public ShopRestockRule Rule;
        public double LastCycle;
        public double NextDue;
    }

    private readonly List<Schedule> schedules = new List<Schedule>();
    private ShopTradeDepot depot;
    private ShopRestockProfile activeProfile;
    private IShopRestockPolicy policyOverride;
    private IShopRestockContextProvider contextOverride;
    private IShopRestockDelivery deliveryOverride;
    private IShopRestockClock clock;
    private bool processing;
    private bool reevaluate;
    private readonly FixedRestockPolicy fixedPolicy = new FixedRestockPolicy();
    private readonly DirectShopRestockDelivery directDelivery = new DirectShopRestockDelivery();

    private void Awake() { depot = GetComponent<ShopTradeDepot>(); }
    private void Update() { Tick(GameTime); }

    // 接入统一游戏时钟时使用同一时间域；替换服务后重建计时，不立即补货。
    public void SetServices(IShopRestockPolicy policy = null, IShopRestockContextProvider contextProvider = null,
        IShopRestockDelivery delivery = null, IShopRestockClock timeSource = null)
    {
        policyOverride = policy; contextOverride = contextProvider; deliveryOverride = delivery;
        clock = timeSource ?? new ScaledShopRestockClock();
        activeProfile = null; schedules.Clear();
    }

    public void RequestReevaluation() { reevaluate = true; }

    public double GetNextRestockTime(string itemId)
    {
        foreach (var schedule in schedules)
            if (schedule.Rule.product && schedule.Rule.product.itemID == itemId) return schedule.NextDue;
        return double.PositiveInfinity;
    }

    public void Tick(double now)
    {
        if (processing || !isActiveAndEnabled || !profile || !Finite(now) || now < 0) return;
        if (!depot) depot = GetComponent<ShopTradeDepot>();
        if (!depot || !depot.shop) return;
        processing = true;
        try
        {
            if (activeProfile != profile) Initialize(now);
            bool requested = reevaluate; reevaluate = false;
            foreach (var schedule in schedules)
            {
                if (!schedule.Rule.enabled || !schedule.Rule.product) continue;
                if (requested || now >= schedule.NextDue) Evaluate(schedule, now, requested && now < schedule.NextDue);
            }
        }
        catch (Exception exception)
        {
            LastReason = "补货服务异常，已延后重试：" + exception.Message;
            foreach (var schedule in schedules)
                if (schedule.NextDue <= now) schedule.NextDue = now + MinimumInterval;
            Debug.LogException(exception, this);
        }
        finally { processing = false; }
    }

    private double MinimumInterval => Finite(profile.minimumIntervalSeconds) ? Math.Max(1, profile.minimumIntervalSeconds) : 1;

    private void Initialize(double now)
    {
        activeProfile = profile; schedules.Clear();
        depot.Economy.SetRetention(profile.statisticsWindowSeconds);
        var ids = new HashSet<string>();
        if (profile.products == null) return;
        foreach (var rule in profile.products)
        {
            if (rule == null || !rule.product || string.IsNullOrWhiteSpace(rule.product.itemID)) continue;
            if (!ids.Add(rule.product.itemID)) { LastReason = "忽略重复的补货商品：" + rule.product.itemID; continue; }
            schedules.Add(new Schedule { Rule = rule, LastCycle = now, NextDue = now + SafeInterval(rule.intervalSeconds, rule) });
        }
    }

    private void Evaluate(Schedule schedule, double now, bool scheduleOnly)
    {
        var rule = schedule.Rule;
        // 调用外部扩展前先推进时间，失败或重入也不能在同一周期重复发货。
        double previousCycle = schedule.LastCycle;
        schedule.NextDue = now + SafeInterval(rule.intervalSeconds, rule);
        if (!scheduleOnly) schedule.LastCycle = now;
        IShopRestockPolicy policy = policyOverride ?? (profile.policy ? profile.policy as IShopRestockPolicy : fixedPolicy);
        IShopRestockContextProvider provider = contextOverride ?? (contextProviderComponent
            ? contextProviderComponent as IShopRestockContextProvider
            : new DefaultShopRestockContextProvider(profile.statisticsWindowSeconds));
        IShopRestockDelivery delivery = deliveryOverride ?? (deliveryComponent ? deliveryComponent as IShopRestockDelivery : directDelivery);
        if (policy == null || provider == null || delivery == null)
        { LastReason = "补货扩展未实现所需接口"; return; }
        var context = provider.GetContext(depot, rule, now, Math.Max(0, now - previousCycle));
        // 库存及预留始终取权威来源，不允许环境数据提供者绕过容量限制。
        context.CurrentStock = depot.Stock(rule.product.itemID);
        context.PendingPurchaseQuantity = TraderManager.Instance
            ? TraderManager.Instance.GetPendingPurchaseQuantity(depot, rule.product.itemID) : 0;
        context.PendingSupplyQuantity = Math.Max(0, delivery.GetPendingQuantity(depot, rule.product));
        var decision = policy.Evaluate(context);
        double interval = SafeInterval(decision.NextIntervalSeconds, rule);
        schedule.NextDue = scheduleOnly ? Math.Max(now + MinimumInterval, previousCycle + interval) : now + interval;
        if (scheduleOnly) return;
        long occupied = context.CurrentStock + (long)context.PendingPurchaseQuantity + context.PendingSupplyQuantity;
        long shortage = Math.Max(0L, (long)rule.targetStock - occupied);
        int count = (int)Math.Min(shortage, Math.Min(Math.Max(0, decision.AddQuantity), Math.Max(0, profile.maximumQuantityPerCycle)));
        if (count <= 0) { LastReason = "本轮无需补货"; return; }
        var request = new RestockDeliveryRequest(Guid.NewGuid().ToString("N"), depot, rule.product, count, now);
        LastReason = delivery.TryRequest(request) ? $"已接受 {rule.product.itemName} 补货 {count} 件" : "补货请求失败，等待下一周期";
    }

    private double SafeInterval(double interval, ShopRestockRule rule)
    {
        if (!Finite(interval) || interval <= 0) interval = rule.intervalSeconds;
        if (!Finite(interval) || interval <= 0) interval = MinimumInterval;
        return Math.Max(MinimumInterval, interval);
    }
    private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}
