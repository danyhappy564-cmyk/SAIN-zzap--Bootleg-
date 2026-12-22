using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Comfort.Common;
using EFT;
using HarmonyLib;
using SAIN.Components.PlayerComponentSpace;
using SAIN.Helpers;
using SAIN.Models.Structs;
using SAIN.Preset.Shared.Enums;
using SAIN.SAINComponent.Classes.EnemyClasses;
using UnityEngine;

namespace SAIN.Components;

public class GrenadeController(BotManagerComponent controller) : BotManagerBase(controller)
{
    public event Action<Grenade, float> OnGrenadeCollision;

    public event Action<Grenade, Vector3, string> OnGrenadeThrown;

    public event Action<Grenade, Vector3> OnGrenadeDangerUpdated;

#if SPT5
    // Interop events: `+=` wraps the handler in a new native delegate every call, so `-=` never matches (kb 11.21). One
    // native delegate per handler is kept and passed to add_/remove_ directly.
    private GlobalEventDispatcher.GrenadeThrow _grenadeThrowNative;
    private GlobalEventDispatcher.GrenadeExplosive _grenadeExplosiveNative;

    public void Subscribe(GlobalEventDispatcher eventHandler)
    {
        _grenadeThrowNative ??= Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<GlobalEventDispatcher.GrenadeThrow>(
            new Action<Grenade, Vector3, Vector3, float>(GrenadeThrown)
        );
        _grenadeExplosiveNative ??= Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<GlobalEventDispatcher.GrenadeExplosive>(
            new Action<Vector3, int, bool, float, float, int>(GrenadeExplosionByRaidId)
        );
        eventHandler.add_OnGrenadeThrow(_grenadeThrowNative);
        eventHandler.add_OnGrenadeExplosive(_grenadeExplosiveNative);
    }

    public void UnSubscribe(GlobalEventDispatcher eventHandler)
    {
        if (_grenadeThrowNative != null)
        {
            eventHandler.remove_OnGrenadeThrow(_grenadeThrowNative);
        }
        if (_grenadeExplosiveNative != null)
        {
            eventHandler.remove_OnGrenadeExplosive(_grenadeExplosiveNative);
        }
    }

    // EFT 1.3.5 passes the thrower's raid id where 4.1 passed the profile id.
    private void GrenadeExplosionByRaidId(Vector3 explosionPosition, int playerRaidId, bool isSmoke, float smokeRadius, float smokeLifeTime, int throwableId)
    {
        GrenadeExplosion(explosionPosition, Spt5Players.ProfileIdFromRaidId(playerRaidId), isSmoke, smokeRadius, smokeLifeTime, throwableId);
    }
#else
    public void Subscribe(GlobalEventDispatcher eventHandler)
    {
        eventHandler.OnGrenadeThrow += GrenadeThrown;
        eventHandler.OnGrenadeExplosive += GrenadeExplosion;
    }

    public void UnSubscribe(GlobalEventDispatcher eventHandler)
    {
        eventHandler.OnGrenadeThrow -= GrenadeThrown;
        eventHandler.OnGrenadeExplosive -= GrenadeExplosion;
    }
#endif

    public void GrenadeCollided(Grenade grenade, float maxRange)
    {
        OnGrenadeCollision?.Invoke(grenade, maxRange);
    }

    private void GrenadeExplosion(
        Vector3 explosionPosition,
        string playerProfileID,
        bool isSmoke,
        float smokeRadius,
        float smokeLifeTime,
        int throwableId
    )
    {
        if (!Singleton<GlobalEventDispatcher>.Instantiated || playerProfileID == null)
        {
            return;
        }

        Player player = GameWorld.GetAlivePlayerByProfileID(playerProfileID);
        if (player != null)
        {
            if (!isSmoke)
            {
                RegisterGrenadeExplosionForSAINBots(explosionPosition, player, playerProfileID, 200f);
            }
            else
            {
                RegisterGrenadeExplosionForSAINBots(explosionPosition, player, playerProfileID, 50f);

                float radius = smokeRadius * HelpersGClass.SMOKE_GRENADE_RADIUS_COEF;
                Vector3 position = player.Position;

                if (BotController.DefaultController != null)
                {
                    foreach (var keyValuePair in BotController.DefaultController.Groups())
                    {
                        foreach (BotsGroup botGroupClass in keyValuePair.Value.GetGroups(true))
                        {
                            botGroupClass.AddSmokePlace(explosionPosition, smokeLifeTime, radius, position);
                        }
                    }

                    if (BotController.DefaultController.BotSmokesVisionSystem != null)
                    {
                        BotController.DefaultController.BotSmokesVisionSystem.TryAddGrenade(throwableId, explosionPosition);
                    }
                }
            }
        }
    }

    private const float CLOSE_BLAST_KNOWN_DIST = 25f;

    // EFT keys spawned bots by their BotOwner in the group's enemy list (BotSpawner.SetBotAsEnemy), so a lookup by the Player
    // object misses them - compare profile ids.
    private static bool GroupHasEnemy(BotsGroup group, string profileId)
    {
        foreach (IPlayer key in group.Enemies.Keys)
        {
            if (key != null && key.ProfileId == profileId)
            {
                return true;
            }
        }
        return false;
    }

    private const float THROWER_ERROR_SHARE = 0.5f;
    private const float KNOWN_THROWER_TIME = 10f;

    private static bool IsSquadmate(BotComponent bot, Player thrower)
    {
        var members = bot.Squad?.Members;
        return members != null && members.ContainsKey(thrower.ProfileId);
    }

    private void RegisterGrenadeExplosionForSAINBots(Vector3 explosionPosition, Player player, string playerProfileID, float range)
    {
        // Play a sound with the input range.
        Singleton<GlobalEventDispatcher>.Instance?.PlaySound(player, explosionPosition, range, AISoundType.gun);
        float currentTime = Time.time;
        // We dont want bots to think the grenade explosion was a place they heard an enemy, so set this manually.
        foreach (var bot in Bots.Values)
        {
            if (bot?.BotActive == true)
            {
                float distance = (bot.Position - explosionPosition).magnitude;
                if (distance < range)
                {
                    Enemy enemy = bot.EnemyController.GetEnemy(playerProfileID, true);
                    if (enemy == null && distance < CLOSE_BLAST_KNOWN_DIST && player != null && !IsSquadmate(bot, player))
                    {
                        // zzap: a frag going off 25m away is noticed by anyone. SAIN only turned the blast into an
                        // estimated thrower position for bots that already knew the thrower, so a squad busy with
                        // something else (field report: 4-man squad ignored the fight next door, grenades included)
                        // didn't react. Add the thrower (hostility is checked by CheckAddEnemy -> EnemyInfo).
                        enemy = bot.EnemyController.CheckAddEnemy(player);
                        // 10/12 sim: all 3 blasts came out "not hostile", but one of those throwers killed that bot later -
                        // CheckAddEnemy only finds players already in the group's enemy list. Hostile but not listed yet
                        // -> add him to the group first (same check SimLabProbe uses), then try again.
                        string blastWhy = enemy != null ? "blast.newEnemy" : "blast.notHostile";
                        var group = bot.BotOwner?.BotsGroup;
                        if (enemy == null && group != null && !GroupHasEnemy(group, player.ProfileId) && group.IsPlayerEnemy(player))
                        {
                            group.AddEnemy(player, EBotEnemyCause.checkAddTODO);
                            enemy = bot.EnemyController.CheckAddEnemy(player);
                            blastWhy = enemy != null ? "blast.newEnemy.addedToGroup" : "blast.addToGroupFailed";
                        }
                        var mover = bot.BotOwner?.Mover;
                        SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count(blastWhy);
                        Logger.LogWarning(
                            $"[BlastHeard] [{bot.name}] [{bot.Info.Personality}] ({bot.Info.Profile.WildSpawnType}) frag {distance:0}m away from {player.Profile?.Nickname} ({player.Profile?.Info?.Settings?.Role}) it didn't know: "
                                + $"{(enemy != null ? "now known" : "not hostile/no enemy info")} | SAINLayersActive={bot.SAINLayersActive} "
                                + $"brainLayer={bot.BotOwner?.Brain?.ActiveLayerName()} moverPaused={mover?.Pause}"
                        );
                    }
                    if (enemy != null)
                    {
                        float dispersion = distance / 10f;
                        if (!enemy.IsVisible)
                        {
                            // zzap Rebuild (SAIN rc2 9342ca02): a blast is heard where it lands. It tells a bot that the thrower is
                            // within a throw of it and little more.
                            Vector3 thrown = enemy.EnemyPosition - explosionPosition;
                            thrown.y = 0f;
                            dispersion = Mathf.Max(dispersion, thrown.magnitude * THROWER_ERROR_SHARE);
                        }
                        Vector3 random = UnityEngine.Random.onUnitSphere * dispersion;
                        random.y = 0;
                        // A position the bot learned a moment ago beats a guess from the blast
                        Vector3 estimatedThrowPosition =
                            !enemy.IsVisible
                            && enemy.LastKnownPosition is Vector3 known
                            && enemy.TimeSinceLastKnownUpdated < KNOWN_THROWER_TIME
                                ? known
                                : enemy.EnemyPosition + random;

                        SAINHearingReport report = new()
                        {
                            position = estimatedThrowPosition,
                            soundType = SAINSoundType.GrenadeExplosion,
                            placeType = EEnemyPlaceType.Hearing,
                            isDanger = distance < 100f || enemy.InLineOfSight,
                            shallReportToSquad = true,
                        };
                        enemy.Hearing.SetHeard(report, currentTime);
                    }
                }
            }
        }
    }

    private void GrenadeThrown(Grenade grenade, Vector3 position, Vector3 force, float mass)
    {
        if (grenade == null || ActiveGrenades.ContainsKey(grenade))
        {
            return;
        }

        Player player = GameWorld.GetAlivePlayerByProfileID(grenade.ProfileId);
        if (player == null)
        {
            // zzap: not an error - the thrower is no longer alive (10/12 sim: a grenade of Partisan's 2 min after he was last
            // seen - his tripwire / mine going off after his death, or a grenade dropped as he died). Nobody to credit, so the
            // danger tracking is skipped; a counter and one info line instead of an [Error] (the sim counted it as a bug).
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("nade.throwerNotAlive");
            Logger.LogInfo($"Grenade from a player who isn't alive any more (ID {grenade.ProfileId}) - skipped");
            return;
        }
        if (!player.HealthController.IsAlive)
        {
            return;
        }

        Vector3 dangerPoint = Vector.DangerPoint(position, force, mass);
#if SPT5
        NativeEvents.Add<Il2CppSystem.Action<Throwable>>(grenade, "DestroyEvent", grenade.add_DestroyEvent, grenadeDestroyed);
#else
        grenade.DestroyEvent += grenadeDestroyed;
#endif
        Singleton<GlobalEventDispatcher>.Instance?.PlaySound(player, grenade.transform.position, 20f, AISoundType.gun);
        OnGrenadeThrown?.Invoke(grenade, dangerPoint, grenade.ProfileId);
        if (GameWorldComponent.TryGetPlayerComponent(player, out PlayerComponent playerComponent))
        {
            List<PlayerComponent> RelevantPlayers = [];
            foreach (var otherPlayer in playerComponent.OtherPlayersData.DataDictionary.Values)
            {
                if (otherPlayer.DistanceData.Distance < 125f && otherPlayer.OtherPlayerComponent.IsSAINBot)
                {
                    RelevantPlayers.Add(otherPlayer.OtherPlayerComponent);
                }
            }
            ActiveGrenades[grenade] = RelevantPlayers;
            BotController.StartCoroutine(GrenadeTracker(grenade, playerComponent, RelevantPlayers, dangerPoint));
        }
    }

    public readonly Dictionary<Throwable, List<PlayerComponent>> ActiveGrenades = [];

    private void grenadeDestroyed(Throwable Grenade)
    {
        ActiveGrenades.Remove(Grenade);
    }

    private IEnumerator GrenadeTracker(Grenade Grenade, PlayerComponent Thrower, List<PlayerComponent> RelevantPlayers, Vector3 DangerPoint)
    {
#if SPT5
        Rigidbody Rigidbody = Grenade.Rigidbody;
#else
        Rigidbody Rigidbody = (Rigidbody)_rigidBodyField.GetValue(Grenade);
#endif

        if (Rigidbody == null)
        {
#if DEBUG
            Logger.LogError("RigidBody Null");
#endif
            yield break;
        }
        while (Grenade != null && BotController != null && Rigidbody != null)
        {
            Vector3 Velocity = Rigidbody.velocity;
            if (Velocity.magnitude < 0.1f)
            {
                OnGrenadeDangerUpdated?.Invoke(Grenade, Grenade.transform.position);
            }
            else if (Velocity.y < 0)
            {
                Vector3 VelocityNormal = Velocity.normalized;
                if (
                    Vector3.Dot(VelocityNormal, Vector3.down) > 0.5f
                    && Physics.Raycast(
                        Grenade.transform.position,
                        VelocityNormal,
                        out RaycastHit Hit,
                        5,
                        LayersMaskController.HighPolyWithTerrainMask
                    )
                )
                {
                    OnGrenadeDangerUpdated?.Invoke(Grenade, Hit.point);
                }
            }
            yield return null;
        }
    }

    static GrenadeController()
    {
#if !SPT5
        _rigidBodyField = AccessTools.Field(typeof(Throwable), "Rigidbody");
#endif
    }

#if !SPT5
    private static FieldInfo _rigidBodyField;
#endif
}
