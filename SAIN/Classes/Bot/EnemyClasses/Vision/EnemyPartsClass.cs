using System.Collections.Generic;
using SAIN.Components.PlayerComponentSpace;

namespace SAIN.SAINComponent.Classes.EnemyClasses;

public class EnemyPartsClass
{
    public EnemyPartsClass(PlayerComponent enemyPlayerComp)
    {
        CreatePartDatas(enemyPlayerComp);
        PartsArray = [.. Parts.Values];
    }

    public bool CanBeSeen { get; private set; }

    public bool LineOfSight { get; private set; }

    public bool CanShoot { get; private set; }

    public Dictionary<EBodyPart, EnemyPartDataClass> Parts { get; } = [];

    public EnemyPartDataClass[] PartsArray { get; private set; }

    internal void OnVisibilityChanged(bool visible)
    {
        if (Parts.TryGetValue(EBodyPart.Chest, out EnemyPartDataClass chest))
        {
            chest.TrackClearPoint = visible;
            if (visible)
            {
                chest.ClearPointTime = -1f;
            }
        }
    }

    /// <summary>Where his chest was last fully open to this bot, now that he is out of sight.</summary>
    internal bool TryGetLastClearChest(float currentTime, float maxAge, out UnityEngine.Vector3 point)
    {
        point = default;
        if (!Parts.TryGetValue(EBodyPart.Chest, out EnemyPartDataClass chest) || chest.TrackClearPoint
            || chest.ClearPointTime < 0f || currentTime - chest.ClearPointTime > maxAge)
        {
            return false;
        }
        point = chest.ClearPoint;
        return true;
    }

    public void Update(float currentTime)
    {
        CanBeSeen = false;
        LineOfSight = false;
        CanShoot = false;
        foreach (var part in PartsArray)
        {
            part.Update(currentTime);
            if (!CanShoot && part.CanShoot)
            {
                CanShoot = true;
            }

            if (!LineOfSight && part.LineOfSight)
            {
                LineOfSight = true;
            }

            if (!CanBeSeen && part.CanBeSeen)
            {
                CanBeSeen = true;
            }
        }
    }

    private void CreatePartDatas(PlayerComponent enemyPlayer)
    {
        var parts = enemyPlayer.BodyParts.Parts;
        foreach (var bodyPart in parts)
        {
            // Zombie skeletons do not have every collider, and a part without one cannot be sampled
            if (bodyPart.Value.Colliders.Count == 0)
            {
                continue;
            }
            Parts.Add(bodyPart.Key, new EnemyPartDataClass(bodyPart.Key, bodyPart.Value.Transform, bodyPart.Value.Colliders));
        }
    }
}
