using UnityEngine;
using TMPro;
using System.Collections.Generic;

public class currency : MonoBehaviour
{
    [Header("=== 初始配置 ===")]
    public float startingMoney = 5000f; // 在 Inspector 中设置初始金额

    // 运行时金钱（静态属性，全局可用）
    private static float _money; 
    private static readonly Dictionary<string, float> reservations = new Dictionary<string, float>();
    public static float Reserved { get { float total = 0; foreach (float amount in reservations.Values) total += amount; return total; } }
    public static float Available => Mathf.Max(0, Money - Reserved);
    public static bool TryReserve(string id, float amount)
    {
        if (amount < 0 || float.IsNaN(amount) || float.IsInfinity(amount) || reservations.ContainsKey(id) || Available < amount) return false;
        reservations.Add(id, amount); return true;
    }
    public static void ReleaseReservation(string id) => reservations.Remove(id);
    public static bool SpendReserved(string id)
    {
        if (!reservations.TryGetValue(id, out float amount) || Money < amount) return false;
        Money -= amount; reservations.Remove(id); return true;
    }
    // 退货只结清货损金额，并一次性解除该订单剩余的资金冻结。
    public static bool TrySettleReservation(string id, float amount)
    {
        if (string.IsNullOrEmpty(id) || amount < 0 || float.IsNaN(amount) || float.IsInfinity(amount) ||
            !reservations.TryGetValue(id, out float reserved) || amount > reserved ||
            float.IsNaN(Money) || float.IsInfinity(Money) || Money < amount) return false;
        Money -= amount;
        reservations.Remove(id);
        return true;
    }
    
    public static float Money 
    { 
        get => _money; 
        set => _money = value; 
    }

    [Header("=== UI 绑定 ===")]
    public TMP_Text moneyText; // 拖入显示玩家余额的文本

    private void Awake()
    {
        // 游戏启动时，将 Inspector 设置的初始金额同步到静态变量
        _money = startingMoney;
        reservations.Clear();
    }

    private void Start()
    {
        UpdateMoneyUI();
    }

    private void Update()
    {
        // 实时刷新（也可以改为事件驱动以节省性能）
        UpdateMoneyUI();
    }

    public void UpdateMoneyUI()
    {
        if (moneyText != null)
        {
            string next = Reserved > 0 ? $"$ {Available:F0}（冻结 {Reserved:F0}）" : $"$ {Money:F0}";
            if (moneyText.text != next) moneyText.text = next;
        }
    }
}
