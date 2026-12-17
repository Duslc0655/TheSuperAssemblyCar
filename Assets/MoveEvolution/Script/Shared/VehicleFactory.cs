using System.Collections.Generic;
using UnityEngine;

public static class VehicleFactory
{
    // position 是車子底部的中心點。NPC 的車 playerControlled 用預設的 false。
    public static VehicleDriver Spawn(CarBlueprint bp, Vector3 position, Quaternion rotation,
                                      bool playerControlled = false, float cellSize = 1f)
    {
        if (bp == null || bp.blocks.Count == 0) return null;
        bp.Upgrade();   // 舊版藍圖（1 格 = 1 m）換成半格網格

        int minX = int.MaxValue, maxX = int.MinValue, minZ = int.MaxValue, maxZ = int.MinValue;
        foreach (var b in bp.blocks)
        {
            PartDef d = CarLibrary.FindPart(b.part);
            Vector3Int s = d != null ? d.FootprintFor(b.Rotation) : Vector3Int.one;
            minX = Mathf.Min(minX, b.x); maxX = Mathf.Max(maxX, b.x + s.x - 1);
            minZ = Mathf.Min(minZ, b.z); maxZ = Mathf.Max(maxZ, b.z + s.z - 1);
        }
        Vector3 footprintCenter = new Vector3((minX + maxX + 1) * 0.5f, 0f, (minZ + maxZ + 1) * 0.5f) * cellSize;

        GameObject root = new GameObject("Vehicle_" + bp.name);
        root.transform.SetPositionAndRotation(position, rotation);

        var blocks = new Dictionary<Vector3Int, GameObject>();
        foreach (var b in bp.blocks)
        {
            PartDef def = CarLibrary.FindPart(b.part);
            if (def == null) continue;
            var cell = new Vector3Int(b.x, b.y, b.z);
            Quaternion rot = def.rotatable ? b.Rotation : Quaternion.identity;
            Vector3Int size = def.FootprintFor(rot);
            GameObject go = PartFactory.Create(def, cellSize, size);
            go.transform.SetParent(root.transform, false);
            go.GetComponent<BlockInfo>().rot = rot;
            go.GetComponent<BlockInfo>().SetLook(b);   // 這一塊的材質、車漆、貼紙
            go.transform.localPosition =
                (new Vector3(cell.x, cell.y, cell.z) + new Vector3(size.x, size.y, size.z) * 0.5f) * cellSize - footprintCenter;
            go.name = def.displayName + " " + cell.x + "," + cell.y + "," + cell.z;
            blocks[cell] = go;
        }

        CarDecor.Apply(blocks, cellSize, bp.equip);   // 車漆、貼紙、材質、配備外觀

        VehicleDriver driver = root.AddComponent<VehicleDriver>();
        EquipmentCatalog.ApplyToDriver(driver, bp.equip);   // 操縱等級、保險桿
        driver.showHud = playerControlled;
        if (!driver.Build(blocks)) { Object.Destroy(root); return null; }
        if (playerControlled) root.AddComponent<PlayerVehicleInput>();
        return driver;
    }
}