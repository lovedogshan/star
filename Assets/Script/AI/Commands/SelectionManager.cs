using System;
using UnityEngine;

public enum WorldSelectionType { None, Cargo, Stockpile, CargoArea }

/// <summary>Exclusive world-object selection, with a separately retained worker for orders.</summary>
[DisallowMultipleComponent]
public sealed class SelectionManager : MonoBehaviour
{
    public WorldSelectionType Type { get; private set; }
    public CargoCrate2D Cargo { get; private set; }
    public Zone Stockpile { get; private set; }
    public CargoInventoryArea CargoArea { get; private set; }
    public Person Worker { get; private set; }
    public event Action Changed;

    public void SelectCargo(CargoCrate2D cargo)
    {
        if (cargo == Cargo && Type == WorldSelectionType.Cargo) return;
        if (CargoArea) CargoArea.Changed -= AreaChanged;
        CargoArea = null;
        Cargo = cargo;
        Stockpile = null;
        Type = cargo ? WorldSelectionType.Cargo : WorldSelectionType.None;
        Changed?.Invoke();
    }

    public void SelectZone(Zone zone)
    {
        if (zone == Stockpile && Type == WorldSelectionType.Stockpile) return;
        if (CargoArea) CargoArea.Changed -= AreaChanged;
        CargoArea = null;
        Stockpile = zone;
        Cargo = null;
        Type = zone == null ? WorldSelectionType.None : WorldSelectionType.Stockpile;
        Changed?.Invoke();
    }

    public void SelectWorker(Person worker) => Worker = worker;
    public void SelectArea(CargoInventoryArea area)
    {
        if (CargoArea) CargoArea.Changed -= AreaChanged;
        CargoArea = area; Cargo = null; Stockpile = null;
        Type = area ? WorldSelectionType.CargoArea : WorldSelectionType.None;
        if (CargoArea) CargoArea.Changed += AreaChanged;
        Changed?.Invoke();
    }
    private void AreaChanged() => Changed?.Invoke();
    private void OnDestroy() { if (CargoArea) CargoArea.Changed -= AreaChanged; }

    public void Clear()
    {
        if (CargoArea) CargoArea.Changed -= AreaChanged;
        CargoArea = null;
        Cargo = null;
        Stockpile = null;
        Type = WorldSelectionType.None;
        Changed?.Invoke();
    }
}
