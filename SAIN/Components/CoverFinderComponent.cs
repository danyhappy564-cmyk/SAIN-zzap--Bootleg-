using System.Collections;
using System.Collections.Generic;
using EFT;
using SAIN.Helpers;
using SAIN.Models.Enums;
using SAIN.Plugin;
using SAIN.Preset;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.SubComponents.CoverFinder;
using UnityEngine;

namespace SAIN.Components.CoverFinder;

public class CoverFinderComponent : BotComponentBase
{
#if SPT5
    public CoverFinderComponent(System.IntPtr pointer)
        : base(pointer) { }
#endif

    private const float FIND_COVER_INTERVAL = 1f / 10f;

    public ECoverFinderStatus CurrentStatus { get; private set; }

    public BotComponent Bot { get; private set; }
    public List<CoverPoint> CoverPoints { get; } = [];
    private CoverAnalyzer CoverAnalyzer { get; set; }

    public void Init(BotComponent bot)
    {
        base.Init(bot.PlayerComponent, bot.BotOwner);
        Bot = bot;

        CoverAnalyzer = new CoverAnalyzer(bot);

        bot.BotActivation.BotActiveToggle.OnToggle += botEnabled;
        bot.BotActivation.BotStandByToggle.OnToggle += botInStandBy;
        bot.OnDispose += botDisposed;
    }

#if DEBUG
    public void Update()
    {
        if (SAINPlugin.LoadedPreset.GlobalSettings.General.Cover.DebugCoverFinder && CoverPoints.Count > 0)
        {
            DebugGizmos.DrawLine(CoverPoints.PickRandom().Position, Bot.Transform.EyePosition, Color.yellow, 0.05f, 0.1f);
        }
    }
#endif

    public override void Dispose()
    {
        base.Dispose();
        StopLooking();
        StopAllCoroutines();
        if (Bot != null)
        {
            Bot.OnDispose -= botDisposed;
            Bot.BotActivation.BotActiveToggle.OnToggle -= botEnabled;
            Bot.BotActivation.BotStandByToggle.OnToggle -= botInStandBy;
        }
        Destroy(this);
    }

    private void botInStandBy(bool value)
    {
        if (value)
        {
            ToggleCoverFinder(false);
        }
    }

    private void botEnabled(bool value)
    {
        if (!value)
        {
            ToggleCoverFinder(false);
        }
    }

    public void ToggleCoverFinder(bool value)
    {
        switch (value)
        {
            case true:
                LookForCover();
                break;

            case false:
                StopLooking();
                break;
        }
    }

    public void LookForCover()
    {
        _findCoverPointsCoroutine ??= StartCoroutine(FindCoverLoop());
    }

    public void StopLooking()
    {
        if (_findCoverPointsCoroutine != null)
        {
            CurrentStatus = ECoverFinderStatus.None;
            StopCoroutine(_findCoverPointsCoroutine);
            _findCoverPointsCoroutine = null;
            CoverPoints.Clear();
        }
    }

    private readonly List<CoverPoint> _scan = [];
    private float _nextGetCollidersTime;
    private readonly SainBotCoverData CoverData = new();

    private IEnumerator FindCoverLoop()
    {
        WaitForSeconds wait = new(FIND_COVER_INTERVAL);
        while (Bot != null)
        {
            Enemy enemy = Bot.EnemyController.GoalEnemy;
            if (enemy != null)
            {
                int max = 5;
                CurrentStatus = ECoverFinderStatus.SearchingColliders;

                if (_nextGetCollidersTime < Time.time)
                {
                    _nextGetCollidersTime = Time.time + 4;
                    SainBotCoverData.BotColliderQueryParams queryParams = new()
                    {
                        origin = Bot.NavMeshPosition + Vector3.up * 0.25f,
                        halfExtents = new Vector3(35, 5, 35),
                        mask = LayersMaskController.HighPolyWithTerrainNoGrassMask,
                        minColliderSize = new(0.25f, GlobalSettingsClass.Instance.General.Cover.CoverMinHeight, 0.25f),
                        maxColliderSize = new(30f, 30f, 30f),
                    };
                    CoverData.OverlapBoxAndFilter(queryParams);
                }
                CoverData.HandleLists(Bot.NavMeshPosition);

                _totalChecked = 0;

                // zzap (10/12 sim: decisions flip-flopping FallBack <-> Search 182x / FallBack <-> Hold 107x within 1.5 s, the enemy
                // unseen throughout): this loop used to Clear() CoverPoints and refill it one collider per frame, so for part of
                // every scan the list was empty or partial - and "is there cover to fall back to" (EnemyDecisionClass.FallBackAllowed,
                // VisibleEnemyUtility's cover option) said no, then yes again a few frames later. Build the new list in a buffer and
                // swap it in when the scan is done.
                _scan.Clear();
                CurrentStatus = ECoverFinderStatus.SearchingColliders;
                List<SainBotColliderData> validCollders = CoverData.ValidCollidersList;
                int validCount = validCollders.Count;
                for (int i = 0; i < validCount; i++)
                {
                    SainBotColliderData colliderData = validCollders[i];
                    Collider collider = colliderData.Collider;
                    if (collider == null)
                    {
#if DEBUG
                        Logger.LogDebug("collider null");
#endif
                        continue;
                    }
                    _totalChecked++;
                    enemy = Bot.EnemyController.GoalEnemy;
                    if (enemy == null || enemy.LastKnownPosition == null)
                    {
#if DEBUG
                        Logger.LogDebug("enemy null");
#endif
                        break;
                    }
                    Vector3 targetPosition = enemy.LastKnownPosition.Value;
                    // botPosition only starts the cover path checks (CoverAnalyzer.CheckPath); the side of the enemy stays from NavMeshPosition
                    Vector3 botPosition = Bot.PathStart;
                    Vector3 targetDirNormal = (targetPosition - Bot.NavMeshPosition).normalized;
                    if (colliderData.CoverPoint != null)
                    {
                        bool rechecked = colliderData.CoverPoint.ShallUpdate(enemy.EnemyProfileId);
                        if (
                            rechecked
                            && !CoverAnalyzer.RecheckCoverPoint(
                                colliderData.CoverPoint,
                                targetPosition,
                                targetDirNormal,
                                botPosition,
                                out _
                            )
                        )
                        {
                            colliderData.CoverPoint.CoverData.IsBad = true;
                        }
                        else
                        {
                            colliderData.CoverPoint.CoverData.IsBad = false;
                            _scan.Add(colliderData.CoverPoint);
                        }
                        if (rechecked)
                        {
                            // A point that did not move would otherwise be checked again in every scan
                            colliderData.CoverPoint.CoverData.TimeLastUpdated = Time.time;
                        }
                    }
                    else if (
                        CoverAnalyzer.CheckCreateNewCoverPoint(
                            collider,
                            targetPosition,
                            botPosition,
                            targetDirNormal,
                            out CoverPoint newPoint,
                            out _
                        )
                    )
                    {
                        _scan.Add(newPoint);
                        colliderData.CoverPoint = newPoint;
                        CoverData.ValidCollidersList[i] = colliderData;
                    }
                    if (_scan.Count >= max)
                    {
                        break;
                    }

                    yield return null;
                }
                sort(_scan.Count, _scan);
                CoverPoints.Clear();
                CoverPoints.AddRange(_scan);
                _scan.Clear();
#if DEBUG
                log(CoverPoints.Count);
#endif
            }
            CurrentStatus = ECoverFinderStatus.None;
            yield return wait;
        }
    }

    private void sort(int coverCount, List<CoverPoint> points)
    {
        if (coverCount < 2)
        {
            return;
        }

        OrderPointsByPathDist(points);
    }

    private void log(int coverCount)
    {
        if (!DebugCoverFinder)
        {
            return;
        }

        if (_debugLogTimer < Time.time)
        {
            _debugLogTimer = Time.time + 1f;
            if (coverCount > 0)
            {
                Logger.LogInfo(
                    $"[{BotOwner.name}] - Found [{coverCount}] CoverPoints. Colliders checked: [{_totalChecked}] Collider Array Size = [{CoverData.ValidCollidersList.Count}]"
                );
            }
            else
            {
                Logger.LogWarning(
                    $"[{BotOwner.name}] - No Cover Found! Valid Colliders checked: [{_totalChecked}] Collider Array Size = [{CoverData.ValidCollidersList.Count}]"
                );
            }
        }
    }

    public static void OrderPointsByPathDist(List<CoverPoint> points)
    {
        points.Sort((x, y) => x.PathData.PathLength.CompareTo(y.PathData.PathLength));
    }

    public void OnDestroy()
    {
        StopLooking();
        StopAllCoroutines();
    }

    private void botDisposed()
    {
        Dispose();
    }

    private int _totalChecked;
    private float _debugLogTimer = 0f;
    private Coroutine _findCoverPointsCoroutine;

    public static bool PerformanceMode { get; private set; } = false;
    public static float CoverMinHeight { get; private set; } = 0.5f;
    public static float CoverMinEnemyDist { get; private set; } = 5f;
    public static float CoverMinEnemyDistSqr { get; private set; } = 25f;
    public static bool DebugCoverFinder { get; private set; } = false;

    static CoverFinderComponent()
    {
        PresetHandler.OnPresetUpdated += updateSettings;
        updateSettings(SAINPresetClass.Instance);
    }

    private static void updateSettings(SAINPresetClass preset)
    {
        PerformanceMode = SAINPlugin.LoadedPreset.GlobalSettings.General.Performance.PerformanceMode;
        CoverMinHeight = SAINPlugin.LoadedPreset.GlobalSettings.General.Cover.CoverMinHeight;
        CoverMinEnemyDist = SAINPlugin.LoadedPreset.GlobalSettings.General.Cover.CoverMinEnemyDistance;
        CoverMinEnemyDistSqr = CoverMinEnemyDist * CoverMinEnemyDist;
        DebugCoverFinder = SAINPlugin.LoadedPreset.GlobalSettings.General.Cover.DebugCoverFinder;
    }
}
