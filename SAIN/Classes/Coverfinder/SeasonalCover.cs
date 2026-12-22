using SAIN.Helpers;
using System;
using System.Runtime.CompilerServices;
using SAIN.Preset.Shared.GlobalSettings;
using UnityEngine;

namespace SAIN.SAINComponent.SubComponents.CoverFinder;

/// <summary>
/// zzap (2026-11-29, from COMET by Chazut, MIT - "autumn and winter foliage cover", Client/SeasonalCoverAdapter.cs): players and
/// clips showed bots hiding behind bare autumn bushes. EFT's autumn / late autumn / winter only changes the bushes' materials -
/// their Foliage colliders stay, and SAIN's cover finder took them as cover like any wall (1st stage Woods: ~12% of the cover offered
/// is bush-only in every season). In those seasons a cover point whose collider is foliage is refused, and so is a point standing
/// inside foliage (1 m up) unless something solid (HighPolyCollider / Terrain) is within 3 m toward the threat - a trunk or a rock
/// among the branches still counts. Summer and spring keep bushes as concealment; vision and the colliders are not changed.
/// F6 General > Cover > No Bush Cover In Autumn / Winter.
/// </summary>
public static class SeasonalCover
{
    private static float _nextSeasonCheck = -1f;
    private static bool _bare;

    /// <summary>Autumn, late autumn or winter, with the setting on (re-read every 5 s).</summary>
    public static bool BareSeason
    {
        get
        {
            float now = Time.time;
            if (now >= _nextSeasonCheck || now < _nextSeasonCheck - 10f)
            {
                _nextSeasonCheck = now + 5f;
                _bare = false;
                try
                {
                    if (GlobalSettingsClass.Instance?.General?.Cover?.NoBushCoverInBareSeasons == true && SeasonsController.Controller != null)
                    {
                        var season = SeasonsController.Controller.Season;
                        _bare = season == ESeason.Autumn || season == ESeason.AutumnLate || season == ESeason.Winter;
                    }
                }
                catch (Exception)
                {
                    _bare = false;
                }
            }
            return _bare;
        }
    }

    public static bool IsFoliage(Collider collider) =>
        collider != null && ((1 << collider.gameObject.layer) & (int)LayersMaskController.Foliage) != 0;

    private static readonly Collider[] _overlaps = new Collider[8];

    /// <summary>The standing point (1 m up) is inside a bush.</summary>
    public static bool InFoliage(Vector3 position)
    {
        try
        {
            return GameArrays.OverlapSphere(position + Vector3.up, 0.05f, _overlaps, LayersMaskController.Foliage, QueryTriggerInteraction.Collide) > 0;
        }
        finally
        {
            Array.Clear(_overlaps, 0, _overlaps.Length);
        }
    }

    /// <summary>Solid world geometry within 3 m from the body toward the threat (not behind the bot nor past the enemy).</summary>
    public static bool SolidBetween(Vector3 position, Vector3 threat)
    {
        Vector3 toward = threat - position;
        float distance = toward.magnitude;
        return distance > 0f
            && Physics.Raycast(position + Vector3.up, toward / distance, Mathf.Min(distance, 3f), LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore);
    }

    public static bool BareFoliageAt(Vector3 position, Vector3 threat) => InFoliage(position) && !SolidBetween(position, threat);

    private sealed class Check
    {
        public bool Checked, Inside;
        public Vector3 Position;
    }

    private static readonly ConditionalWeakTable<CoverPoint, Check> _checks = new();

    /// <summary>For points found earlier (retained, or from before the analyzer test): may the bot use this one now?</summary>
    public static bool Usable(CoverPoint point, Vector3? threat)
    {
        if (point == null || !BareSeason)
        {
            return true;
        }
        if (IsFoliage(point.Collider))
        {
            return false;
        }
        var check = _checks.GetOrCreateValue(point);
        if (!check.Checked || check.Position != point.Position)
        {
            check.Inside = InFoliage(point.Position);
            check.Position = point.Position;
            check.Checked = true;
        }
        if (!check.Inside)
        {
            return true;
        }
        return threat.HasValue && SolidBetween(point.Position, threat.Value);
    }
}
