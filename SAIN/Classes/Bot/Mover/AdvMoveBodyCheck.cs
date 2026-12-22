using SAIN.Helpers;
using System;
using System.Collections.Generic;
using System.Text;
using EFT;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.Mover;

/// <summary>
/// zzap 12-01 (user on sim-J: w006/w013/w018 dives and w017/w022 slides showed the bot gliding along in its crouch pose - "앉은
/// 자세로 슬라이딩" - and w014 dove in a contorted pose - "이상한 자세로 돌핀 점프"; always the same bots: EpicRangeTime 3/3,
/// Andrudis 3/3). Advanced Movement poses a body by bone NAME (the first transform of that name under the body animator) and
/// takes each bone's rest pose from the first skinned mesh that uses it. Some outfits/gear carry their own copy of a skeleton
/// or a mesh with a different rest pose: the clip then drives a copy nobody sees (the crouch body glides), or real bones from a
/// wrong rest pose (the body twists). Once per bot and raid this checks, for the 14 bones the clips move, that the first
/// transform of that name IS the bone the body meshes are skinned to (12-01 sim-L: the bots with a copied skeleton in their
/// top mesh - 'Mesh/upper_usec_std/Skeleton' - glided crouched every time; rest-pose differences between meshes turned out
/// harmless and are not judged; a twisted body is caught while it moves, BotAdvancedMoves.SamplePose). A bot that fails never slides or dives (BotAdvancedMoves.CanStart); the result goes to the sim journal.
/// Reads the bot's own transforms and meshes only - nothing of the mod is called.
/// </summary>
internal static class AdvMoveBodyCheck
{
    public sealed class Result
    {
        public bool Ok;
        public string Detail;

        /// <summary>The skeleton is reached, but the frame the clips are laid in would come out twisted (see Twist).</summary>
        public bool Twist;
        public string TwistDetail;
    }

    /// <summary>Rest-pose frames this far apart (degrees) between the first meshes and the body mesh twist the clip.</summary>
    private const float TWIST_ANGLE = 30f;

    /// <summary>At or past this (degrees) the frames are just turned round, which the clips survive (12-01 sim-Q).</summary>
    private const float TWIST_MIRROR_ANGLE = 170f;

    private static readonly string[] BoneNames =
    {
        "Base HumanPelvis", "Base HumanSpine1", "Base HumanSpine2", "Base HumanSpine3", "Base HumanNeck", "Base HumanHead",
        "Base HumanLThigh1", "Base HumanLCalf", "Base HumanLFoot", "Base HumanLToe",
        "Base HumanRThigh1", "Base HumanRCalf", "Base HumanRFoot", "Base HumanRToe",
    };

    private static readonly HashSet<string> BoneSet = new(BoneNames);

    private static readonly Dictionary<Player, Result> _cache = new();

    public static void Reset() => _cache.Clear();

    /// <summary>The check for this bot (run once, then cached); <paramref name="fresh"/> is true the first time.</summary>
    public static Result Get(Player player, out bool fresh)
    {
        fresh = false;
        if (player == null)
        {
            return null;
        }
        if (_cache.TryGetValue(player, out Result result))
        {
            return result;
        }
        result = Check(player);
        _cache[player] = result;
        fresh = true;
        return result;
    }

    private static Result Check(Player player)
    {
        try
        {
            Animator animator = Il2.As<AnimationSystem.UnityAnimatorWrapper>(player.BodyAnimatorCommon)?.Animator;
            if (animator == null)
            {
                return new Result { Ok = false, Detail = "body animator is not a Unity Animator" };
            }
            Transform root = animator.transform;

            var first = new Dictionary<string, Transform>();
            var named = new Dictionary<string, int>();
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name;
                if (!BoneSet.Contains(n))
                {
                    continue;
                }
                named[n] = named.TryGetValue(n, out int c) ? c + 1 : 1;
                if (!first.ContainsKey(n))
                {
                    first[n] = t;
                }
            }

            // Which transform each bone really is: the one most meshes are skinned to.
            SkinnedMeshRenderer[] meshes = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var skinnedRefs = new Dictionary<Transform, int>();
            foreach (SkinnedMeshRenderer smr in meshes)
            {
                Transform[] bones = smr.bones;
                if (bones == null)
                {
                    continue;
                }
                for (int i = 0; i < bones.Length; i++)
                {
                    Transform b = bones[i];
                    if (b == null || !BoneSet.Contains(b.name))
                    {
                        continue;
                    }
                    skinnedRefs[b] = skinnedRefs.TryGetValue(b, out int r) ? r + 1 : 1;
                }
            }

            var problems = new List<string>();
            foreach (string name in BoneNames)
            {
                string shortName = name.Substring("Base Human".Length);
                if (!first.TryGetValue(name, out Transform t))
                {
                    problems.Add($"{shortName} missing");
                    continue;
                }
                Transform real = null;
                int best = 0;
                foreach (var pair in skinnedRefs)
                {
                    if (pair.Key != null && pair.Key.name == name && pair.Value > best)
                    {
                        best = pair.Value;
                        real = pair.Key;
                    }
                }
                if (real != null && t != real)
                {
                    problems.Add($"{shortName}: first of {named[name]} named so is not the skinned bone ({Path(t, root)})");
                    continue;
                }
                if (!t.gameObject.activeInHierarchy)
                {
                    problems.Add($"{shortName} inactive");
                    continue;
                }
                // (12-01 sim-L: a first mesh whose rest pose is 90 deg / 1000 m off the others - 20 bots - moved normally every
                // time, so rest poses are not judged; only a copied skeleton predicted the crouched glides.)
            }

            if (problems.Count == 0)
            {
                string twist = TwistCheck(root, first, meshes);
                return new Result
                {
                    Ok = true,
                    Detail = $"ok ({meshes.Length} meshes){(twist != null ? "; TWIST " + twist : "")}",
                    Twist = twist != null,
                    TwistDetail = twist,
                };
            }
            var sb = new StringBuilder();
            for (int i = 0; i < problems.Count && i < 4; i++)
            {
                sb.Append(i == 0 ? "" : "; ").Append(problems[i]);
            }
            if (problems.Count > 4)
            {
                sb.Append($"; +{problems.Count - 4} more");
            }
            return new Result { Ok = false, Detail = sb.ToString() };
        }
        catch (Exception ex)
        {
            return new Result { Ok = false, Detail = "check failed: " + ex.Message };
        }
    }

    private sealed class Rest
    {
        public Quaternion Rotation;
        public Vector3 Position;
        public string Mesh;
    }

    /// <summary>
    /// zzap 12-01 (sim-L/M/N/O flips: _-novichok-_, Coco, ConnorHatesGames, eftisgood - the pelvis kept rolling over from the
    /// first frame, on and off screen): a name-based binder takes each bone's rest pose from the FIRST mesh that uses it and
    /// builds the body's up/right from the neck-pelvis and thigh-thigh rest positions. Many outfit/head meshes carry their rest
    /// poses 1000 m and/or 90 deg away from the body mesh; when all bones come from equally shifted meshes it cancels out
    /// (those bots moved fine), when the neck comes from one mesh and the pelvis from another the frame turns and every bone is
    /// laid in twisted. Rebuild that frame both ways - from the first meshes and from the body mesh (the one using most of the
    /// 14 bones) - and compare each bone's resulting rest rotation. Returns why it would twist, or null.
    /// </summary>
    private static string TwistCheck(Transform root, Dictionary<string, Transform> first, SkinnedMeshRenderer[] meshes)
    {
        var firstRest = new Dictionary<string, Rest>();
        SkinnedMeshRenderer body = null;
        int bodyCount = 0;
        var perMesh = new Dictionary<SkinnedMeshRenderer, Dictionary<string, Rest>>();
        foreach (SkinnedMeshRenderer smr in meshes)
        {
            Transform[] bones = smr.bones;
            Matrix4x4[] bindposes = smr.sharedMesh != null ? smr.sharedMesh.bindposes : null;
            if (bones == null || bindposes == null || bones.Length != bindposes.Length)
            {
                continue;
            }
            Matrix4x4 meshToRoot = root.worldToLocalMatrix * smr.transform.localToWorldMatrix;
            var mine = new Dictionary<string, Rest>();
            for (int i = 0; i < bones.Length; i++)
            {
                Transform b = bones[i];
                if (b == null || !BoneSet.Contains(b.name) || !first.TryGetValue(b.name, out Transform f) || f != b || mine.ContainsKey(b.name))
                {
                    continue;
                }
                Matrix4x4 m = meshToRoot * bindposes[i].inverse;
                var rest = new Rest { Rotation = m.rotation, Position = m.GetColumn(3), Mesh = smr.name };
                mine[b.name] = rest;
                if (!firstRest.ContainsKey(b.name))
                {
                    firstRest[b.name] = rest;
                }
            }
            perMesh[smr] = mine;
            if (mine.Count > bodyCount)
            {
                bodyCount = mine.Count;
                body = smr;
            }
        }
        if (body == null || bodyCount < 6)
        {
            return null;
        }
        Dictionary<string, Rest> bodyRest = perMesh[body];
        Quaternion upFirst = Upright(firstRest);
        Quaternion upBody = Upright(bodyRest);
        float worst = 0f;
        string worstBone = null;
        foreach (var pair in firstRest)
        {
            if (!bodyRest.TryGetValue(pair.Key, out Rest b))
            {
                continue;
            }
            float angle = Quaternion.Angle(upFirst * pair.Value.Rotation, upBody * b.Rotation);
            if (angle > worst)
            {
                worst = angle;
                worstBone = pair.Key;
            }
        }
        // 12-01 sim-Q (61 bots, 51 moves): 44 bots at 177-179 deg moved normally every time (a frame turned all the way round
        // lays the clip the same as an upright one), both bots at 148 deg flipped on their first slide.
        if (worst <= TWIST_ANGLE || worst >= TWIST_MIRROR_ANGLE)
        {
            return null;
        }
        string meshesUsed = $"neck from '{Mesh(firstRest, "Base HumanNeck")}', pelvis from '{Mesh(firstRest, "Base HumanPelvis")}'";
        return $"{worstBone.Substring("Base Human".Length)} would be laid {worst:0} deg off ({meshesUsed}; body mesh '{body.name}')";
    }

    private static string Mesh(Dictionary<string, Rest> rest, string bone) => rest.TryGetValue(bone, out Rest r) ? r.Mesh : "-";

    /// <summary>The rotation that stands a rest pose upright: up = neck - pelvis, right = right thigh - left thigh.</summary>
    private static Quaternion Upright(Dictionary<string, Rest> rest)
    {
        Vector3 P(string n) => rest.TryGetValue(n, out Rest r) ? r.Position : Vector3.zero;
        Vector3 up = P("Base HumanNeck") - P("Base HumanPelvis");
        Vector3 right = P("Base HumanRThigh1") - P("Base HumanLThigh1");
        if (up.sqrMagnitude < 1e-6f || right.sqrMagnitude < 1e-6f)
        {
            return Quaternion.identity;
        }
        up.Normalize();
        right = (right - Vector3.Dot(right, up) * up).normalized;
        if (right.sqrMagnitude < 1e-6f)
        {
            return Quaternion.identity;
        }
        return Quaternion.Inverse(Quaternion.LookRotation(Vector3.Cross(right, up), up));
    }

    private static string Path(Transform t, Transform root)
    {
        var parts = new List<string>();
        for (Transform p = t; p != null && p != root && parts.Count < 6; p = p.parent)
        {
            parts.Add(p.name);
        }
        parts.Reverse();
        return string.Join("/", parts);
    }
}
