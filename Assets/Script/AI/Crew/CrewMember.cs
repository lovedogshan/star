using System.Collections.Generic;
using UnityEngine;

// 玩家船员资格与船只归属独立于导航区域，下船成功后才解除归属。
[DisallowMultipleComponent, RequireComponent(typeof(Person))]
public sealed class CrewMember : MonoBehaviour
{
    public bool playerControlled = true;
    public ShipCrewManifest assignedShip;
    public static readonly List<CrewMember> Active = new List<CrewMember>();
    public Person Person { get; private set; }
    public CrewTransferTask Transfer { get; internal set; }
    public string TransferStatus { get; internal set; }
    private void Awake() { Person = GetComponent<Person>(); }
    private void OnEnable() { if (!Active.Contains(this)) Active.Add(this); }
    private void OnDisable()
    {
        Active.Remove(this);
        if (Transfer != null) Transfer.AbortSafe();
    }
    public bool IsAvailable => isActiveAndEnabled && playerControlled && Person && !Person.IsDead &&
        Person.isActiveAndEnabled && Person.IBehavior && Person.IBehavior.isActiveAndEnabled && !GetComponent<ShopNPC>();

    public string StatusFor(ShipCrewManifest ship)
    {
        if (Transfer != null) return TransferStatus ?? "等待执行";
        if (!string.IsNullOrEmpty(TransferStatus) && assignedShip == ship) return TransferStatus;
        if (Person && Person.CurrentRegion == ship.Interior) return "已在船内";
        if (assignedShip == ship) return "已分配，当前在船外";
        return assignedShip ? "所属：" + assignedShip.DisplayName : "未分配";
    }
}
