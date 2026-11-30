using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

public enum GluttonState : byte
{
    Patrol,    // wanders between rooms, investigates bell rings
    Chase,     // has spotted a player and runs them down
    EatItem,   // walks to a loose item and swallows it
    Attack,    // lunges at a player in reach and bites for damage
    Stunned,   // staggered by holy water
    Flee,      // bolts away with a swallowed item
    Poop       // squats and drops the item somewhere the players have to find it again
}

// The Glutton demon. Think R.E.P.O.: it lumbers around the house, you hear it before you see it,
// and it punishes noise and carelessness.
//
//   Patrol  -> wanders between patrol points. A bell ring makes it come and look.
//   Chase   -> sees a player (or one gets too close) and chases. Loses interest ~4s after losing sight.
//   Attack  -> winds up, lunges, bites. A hit hurts, shoves the player and knocks their item loose.
//   EatItem -> if nobody is around, it swallows a loose supply...
//   Flee    -> ...and runs off with it to a far corner, ideally out of sight.
//   Poop    -> it squats and drops the item there. The team has to find it again.
//   Stunned -> a splash of holy water staggers it. If it was carrying an item, it coughs it up on the spot.
//
// All decisions are made on the server. Clients only read State and animate/play audio.
[RequireComponent(typeof(NavMeshAgent))]
[RequireComponent(typeof(Demon))]
public class Glutton : NetworkBehaviour
{
    [Header("Movement")]
    [SerializeField] private float patrolSpeed = 2.2f;
    [SerializeField] private float chaseSpeed = 5.2f;
    [SerializeField] private float eatSpeed = 3.6f;

    [Header("Senses")]
    [SerializeField] private float sightRange = 14f;
    [SerializeField] private float fieldOfView = 110f;
    [Tooltip("Anyone this close is noticed even from behind (it hears footsteps).")]
    [SerializeField] private float closeSenseRange = 3f;
    [SerializeField] private float hearRange = 28f;
    [SerializeField] private float itemSenseRange = 12f;
    [SerializeField] private float loseSightSeconds = 4f;
    [Tooltip("If a chased player gets farther away than this, it gives up at once and goes back to wandering. " +
             "Keep it larger than Sight Range, so it doesn't start and stop chasing at the edge.")]
    [SerializeField] private float chaseGiveUpRange = 20f;

    [Header("Attack")]
    [SerializeField] private float attackRange = 1.9f;
    [SerializeField] private float attackWindup = 0.5f;
    [SerializeField] private float attackRecovery = 0.5f;
    [SerializeField] private float attackCooldown = 1.4f;
    [SerializeField] private int damage = 25;
    [SerializeField] private float knockback = 9f;

    [Header("Eating")]
    [SerializeField] private float eatDuration = 1.8f;
    [SerializeField] private float biteInterval = 0.45f;
    [Tooltip("How long after dropping an item before it will eat again (so it doesn't re-eat what it just dropped).")]
    [SerializeField] private float eatCooldown = 12f;
    [Tooltip("It won't eat an item again for this long after dropping or coughing it up, so players get a fair chance to use it.")]
    [SerializeField] private float ignoreDroppedItemSeconds = 60f;

    [Header("Fleeing and pooping")]
    [SerializeField] private float fleeSpeed = 6f;
    [Tooltip("It runs to a patrol point at least this far from where it ate.")]
    [SerializeField] private float fleeMinDistance = 12f;
    [Tooltip("Gives up and drops the item wherever it is after this long.")]
    [SerializeField] private float fleeTimeout = 20f;
    [SerializeField] private float poopDuration = 2.2f;
    [Tooltip("Seconds into the squat when the item actually comes out.")]
    [SerializeField] private float poopAt = 1.5f;

    [Header("Stun")]
    [SerializeField] private float stunSeconds = 2.5f;
    [SerializeField] private float stunImmunity = 1.5f;

    [Header("Visuals (assigned on the prefab)")]
    [SerializeField] private Transform visual;
    [SerializeField] private Transform mouth;
    [SerializeField] private Renderer eyeLeft;
    [SerializeField] private Renderer eyeRight;
    [SerializeField] private Material eyeCalm;
    [SerializeField] private Material eyeAngry;
    [SerializeField] private AudioSource audioSource;

    public readonly NetworkVariable<GluttonState> State = new NetworkVariable<GluttonState>(GluttonState.Patrol);

    // ---- server-only brain state ----
    private NavMeshAgent agent;
    private Demon demon;
    private PlayerHealth target;
    private PickupItem eatTarget;
    private Vector3 lastKnownPosition;
    private float lastSeenTime;
    private float waitUntil;
    private bool patrolDestinationSet;
    private float nextAttackTime;
    private bool attackHitDone;
    private float stateStart;
    private float nextEatTime;
    private float nextPathUpdate;
    private bool chewing;
    private float chewStart;
    private float nextBite;
    private float stunUntil;
    private float stunImmuneUntil;
    private float nextRumble;
    private readonly List<PickupItem> eaten = new List<PickupItem>();   // what it is carrying inside it
    private readonly Dictionary<PickupItem, float> noEatUntil = new Dictionary<PickupItem, float>();
    private Vector3 fleeDestination;
    private bool poopDone;

    // ---- visual state (every machine) ----
    private float stateStartLocal;
    private float lastBiteTime = -10f;
    private float lastPoopTime = -10f;
    private Vector3 lastPosition;
    private float smoothSpeed;
    private Vector3 mouthBaseScale = Vector3.one;
    private bool eyesAngry;

    private static AudioClip growlClip;
    private static AudioClip chompClip;
    private static AudioClip plopClip;
    private static readonly RaycastHit[] hitBuffer = new RaycastHit[16];
    private float nextItemScan;

    // Generating the sounds takes a moment, so do it when the game starts instead of the instant the
    // demon appears (which would cause a visible hitch on a slow device).
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void PreloadSounds()
    {
        if (growlClip == null) growlClip = MakeGrowl();
        if (chompClip == null) chompClip = MakeChomp();
        if (plopClip == null) plopClip = MakePlop();
    }

    private void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
        demon = GetComponent<Demon>();
        if (mouth != null) mouthBaseScale = mouth.localScale;
        if (growlClip == null) growlClip = MakeGrowl();
        if (chompClip == null) chompClip = MakeChomp();
        if (plopClip == null) plopClip = MakePlop();
    }

    // Every Glutton in the world, on every machine (the flashlights use it to flicker when one is near).
    public static readonly List<Glutton> All = new List<Glutton>();

    public static float NearestDistance(Vector3 point)
    {
        float best = float.MaxValue;
        foreach (var g in All)
        {
            float d = Vector3.Distance(g.transform.position, point);
            if (d < best) best = d;
        }
        return best;
    }

    public override void OnNetworkSpawn()
    {
        All.Add(this);
        lastPosition = transform.position;
        State.OnValueChanged += OnStateChanged;
        stateStartLocal = Time.time;

        if (!IsServer)
        {
            agent.enabled = false;   // clients just follow the synced position
            return;
        }

        // Put it on the floor of the navigation mesh, then turn the agent on.
        if (NavMesh.SamplePosition(transform.position, out NavMeshHit hit, 10f, NavMesh.AllAreas))
            transform.position = hit.position;
        else
            Debug.LogWarning("Glutton spawned away from the NavMesh. Did the NavMesh get baked?");
        agent.enabled = true;

        BellItem.ServerRung += OnBellRung;
        Demon.ServerHit += OnDemonHit;
        nextRumble = Time.time + Random.Range(6f, 12f);
        SetState(GluttonState.Patrol);
    }

    public override void OnNetworkDespawn()
    {
        All.Remove(this);
        State.OnValueChanged -= OnStateChanged;
        BellItem.ServerRung -= OnBellRung;
        Demon.ServerHit -= OnDemonHit;

        if (IsServer) ReleaseSwallowedWhereTheyAre();   // never leave a supply swallowed forever
    }

    // =====================================================================
    //  SERVER BRAIN
    // =====================================================================

    // The longer the case runs, the angrier (faster) the Glutton gets: up to +40% at 100% rage.
    private static float RageBoost => 1f + 0.4f * (RitualManager.Instance != null && RitualManager.Instance.IsSpawned ? RitualManager.Instance.Rage.Value : 0) / 100f;

    private void Update()
    {
        if (!IsSpawned || !IsServer || !agent.enabled || !agent.isOnNavMesh) return;

        switch (State.Value)
        {
            case GluttonState.Patrol: TickPatrol(); break;
            case GluttonState.Chase: TickChase(); break;
            case GluttonState.EatItem: TickEat(); break;
            case GluttonState.Attack: TickAttack(); break;
            case GluttonState.Stunned: TickStunned(); break;
            case GluttonState.Flee: TickFlee(); break;
            case GluttonState.Poop: TickPoop(); break;
        }
    }

    private void SetState(GluttonState next)
    {
        State.Value = next;
        stateStart = Time.time;
    }

    // ---- Patrol ----

    private void TickPatrol()
    {
        if (TryFindTarget(out PlayerHealth seen))
        {
            StartChase(seen);
            return;
        }

        // Looking for something to eat checks every loose item, so do it a few times a second, not every frame.
        if (Time.time >= nextEatTime && Time.time >= nextItemScan)
        {
            nextItemScan = Time.time + 0.25f;
            if (TryFindItem(out PickupItem item))
            {
                StartEat(item);
                return;
            }
        }

        // An occasional low rumble so players can hear it coming.
        if (Time.time >= nextRumble)
        {
            nextRumble = Time.time + Random.Range(7f, 14f);
            RumbleRpc();
        }

        agent.speed = patrolSpeed * RageBoost;

        if (Time.time < waitUntil)
        {
            agent.isStopped = true;     // pausing to look around
            return;
        }
        agent.isStopped = false;

        if (!patrolDestinationSet)
            PickPatrolDestination();
        else if (Arrived())
        {
            patrolDestinationSet = false;
            waitUntil = Time.time + Random.Range(1f, 3f);
        }
    }

    private void PickPatrolDestination()
    {
        var points = PatrolPoint.All;
        if (points.Count == 0) return;

        for (int attempt = 0; attempt < 6; attempt++)
        {
            Vector3 p = points[Random.Range(0, points.Count)].transform.position;
            if (FlatDistance(p, transform.position) < 4f) continue;   // don't "patrol" to where it already is
            if (GoTo(p)) { patrolDestinationSet = true; return; }
        }
        // Everything was close by; just take any point.
        patrolDestinationSet = GoTo(points[Random.Range(0, points.Count)].transform.position);
    }

    // A bell ring pulls a wandering Glutton over to look.
    private void OnBellRung(BellItem bell, Vector3 position)
    {
        if (State.Value != GluttonState.Patrol) return;
        if (FlatDistance(position, transform.position) > hearRange) return;

        waitUntil = 0f;
        if (GoTo(position)) patrolDestinationSet = true;
    }

    // ---- Chase ----

    private void StartChase(PlayerHealth player)
    {
        target = player;
        lastKnownPosition = player.transform.position;
        lastSeenTime = Time.time;
        eatTarget = null;
        chewing = false;
        SetState(GluttonState.Chase);
        agent.speed = chaseSpeed * RageBoost;
        agent.isStopped = false;
    }

    private void TickChase()
    {
        if (!IsValidTarget(target))
        {
            BackToPatrol(null);
            return;
        }

        // Too far away: stop chasing and go back to wandering, whether or not it can still see them.
        if (FlatDistance(transform.position, target.transform.position) > chaseGiveUpRange)
        {
            BackToPatrol(null);
            return;
        }

        bool sees = CanSee(target, chaseGiveUpRange, false);
        if (sees)
        {
            lastSeenTime = Time.time;
            lastKnownPosition = target.transform.position;
        }

        if (Time.time - lastSeenTime > loseSightSeconds)
        {
            BackToPatrol(lastKnownPosition);   // lost them: go look where they were last seen
            return;
        }

        if (Time.time >= nextPathUpdate)
        {
            nextPathUpdate = Time.time + 0.15f;
            RepathIfNeeded(sees ? target.transform.position : lastKnownPosition);
        }

        float distance = FlatDistance(transform.position, target.transform.position);
        if (sees && distance <= attackRange && Time.time >= nextAttackTime)
            StartAttack();
    }

    private void BackToPatrol(Vector3? lookAt)
    {
        target = null;
        eatTarget = null;
        chewing = false;
        agent.isStopped = false;
        agent.speed = patrolSpeed * RageBoost;
        patrolDestinationSet = false;
        waitUntil = 0f;
        SetState(GluttonState.Patrol);

        if (lookAt.HasValue && GoTo(lookAt.Value))
            patrolDestinationSet = true;
    }

    // ---- Attack ----

    private void StartAttack()
    {
        SetState(GluttonState.Attack);
        attackHitDone = false;
        agent.isStopped = true;
    }

    private void TickAttack()
    {
        if (IsValidTarget(target)) FaceToward(target.transform.position);

        float t = Time.time - stateStart;

        if (!attackHitDone && t >= attackWindup)
        {
            attackHitDone = true;
            nextAttackTime = Time.time + attackCooldown;

            // The bite only lands if the player is still in reach when the lunge ends.
            if (IsValidTarget(target) && FlatDistance(transform.position, target.transform.position) <= attackRange + 0.8f)
            {
                target.ServerDamage(damage, transform.position, knockback);
                AttackHitRpc();
            }
        }

        if (t >= attackWindup + attackRecovery)
        {
            agent.isStopped = false;
            if (IsValidTarget(target))
                SetState(GluttonState.Chase);
            else
                BackToPatrol(null);
        }
    }

    // ---- Eat item ----

    private bool TryFindItem(out PickupItem best)
    {
        best = null;
        float bestDistance = itemSenseRange;
        foreach (var item in PickupItem.All)
        {
            if (item.IsHeld || item.IsEaten) continue;
            if (noEatUntil.TryGetValue(item, out float until) && Time.time < until) continue;   // just dropped it
            float d = FlatDistance(item.transform.position, transform.position);
            if (d >= bestDistance) continue;
            if (!NavMesh.SamplePosition(item.transform.position, out _, 2f, NavMesh.AllAreas)) continue;   // unreachable
            best = item;
            bestDistance = d;
        }
        return best != null;
    }

    private void StartEat(PickupItem item)
    {
        eatTarget = item;
        chewing = false;
        SetState(GluttonState.EatItem);
        agent.speed = eatSpeed * RageBoost;
        agent.isStopped = false;
        GoTo(item.transform.position);
    }

    private void TickEat()
    {
        // A grabbed or swallowed item is no longer on the menu.
        if (eatTarget == null || eatTarget.IsHeld || eatTarget.IsEaten)
        {
            BackToPatrol(null);
            return;
        }

        // Players are a better meal than supplies.
        if (TryFindTarget(out PlayerHealth seen))
        {
            StartChase(seen);
            return;
        }

        float distance = FlatDistance(transform.position, eatTarget.transform.position);

        if (!chewing)
        {
            if (Time.time >= nextPathUpdate)
            {
                nextPathUpdate = Time.time + 0.25f;
                RepathIfNeeded(eatTarget.transform.position);
            }
            if (distance <= 1.5f)
            {
                chewing = true;
                chewStart = Time.time;
                nextBite = Time.time;
                agent.isStopped = true;
            }
            return;
        }

        FaceToward(eatTarget.transform.position);

        if (Time.time >= nextBite)
        {
            nextBite = Time.time + biteInterval;
            BiteRpc();
        }

        if (Time.time - chewStart >= eatDuration)
        {
            bool swallowed = eatTarget.ServerEat();
            if (swallowed) eaten.Add(eatTarget);

            eatTarget = null;
            chewing = false;
            if (swallowed)
            {
                StartFlee();   // it has its prize: run
                return;
            }
            nextEatTime = Time.time + eatCooldown;
            BackToPatrol(null);
        }
    }

    // ---- Flee: run off with the item ----

    private void StartFlee()
    {
        SetState(GluttonState.Flee);
        agent.speed = fleeSpeed * RageBoost;
        agent.isStopped = false;

        if (ChooseFleeDestination(out fleeDestination))
            patrolDestinationSet = false;
        else
            StartPoop();   // nowhere to run to: just drop it here
    }

    // A far-away patrol point, preferably one that no player can currently see.
    private bool ChooseFleeDestination(out Vector3 destination)
    {
        destination = transform.position;
        var far = new List<Vector3>();
        foreach (var point in PatrolPoint.All)
            if (FlatDistance(point.transform.position, transform.position) >= fleeMinDistance)
                far.Add(point.transform.position);

        if (far.Count == 0)   // small map: use the farthest point there is
        {
            float best = 0f;
            foreach (var point in PatrolPoint.All)
            {
                float d = FlatDistance(point.transform.position, transform.position);
                if (d > best) { best = d; destination = point.transform.position; far.Clear(); far.Add(destination); }
            }
            if (far.Count == 0) return false;
        }

        for (int i = far.Count - 1; i > 0; i--)   // shuffle so it doesn't always pick the same spot
        {
            int j = Random.Range(0, i + 1);
            (far[i], far[j]) = (far[j], far[i]);
        }

        foreach (var candidate in far)
        {
            if (SeenByAnyPlayer(candidate)) continue;
            if (GoTo(candidate)) { destination = candidate; return true; }
        }
        foreach (var candidate in far)   // everywhere is watched: run to one anyway
            if (GoTo(candidate)) { destination = candidate; return true; }
        return false;
    }

    private bool SeenByAnyPlayer(Vector3 spot)
    {
        foreach (var p in PlayerHealth.All)
        {
            if (!IsValidTarget(p)) continue;
            if (Vector3.Distance(p.transform.position, spot) > 25f) continue;
            if (HasLineOfSight(p.transform.position, spot + Vector3.up * 1.0f)) return true;
        }
        return false;
    }

    private void TickFlee()
    {
        if (eaten.Count == 0)
        {
            BackToPatrol(null);
            return;
        }

        bool arrived = Arrived() || FlatDistance(transform.position, fleeDestination) < 1.5f;
        if (arrived || Time.time - stateStart > fleeTimeout)
            StartPoop();
        else if (!agent.hasPath && !agent.pathPending)
            GoTo(fleeDestination);
    }

    // ---- Poop: drop the item ----

    private void StartPoop()
    {
        SetState(GluttonState.Poop);
        agent.isStopped = true;
        agent.ResetPath();
        poopDone = false;
    }

    private void TickPoop()
    {
        float t = Time.time - stateStart;

        if (!poopDone && t >= poopAt)
        {
            poopDone = true;
            ExpelItems(transform.position - transform.forward * 1.3f);
            PoopRpc();
        }

        if (t >= poopDuration)
        {
            agent.isStopped = false;
            nextEatTime = Time.time + eatCooldown;   // don't immediately eat what it just dropped
            BackToPatrol(null);
        }
    }

    // Puts everything it swallowed back into the world around a point.
    private void ExpelItems(Vector3 at)
    {
        if (NavMesh.SamplePosition(at, out NavMeshHit hit, 2f, NavMesh.AllAreas)) at = hit.position;

        foreach (var item in eaten)
        {
            if (item == null || !item.IsSpawned) continue;
            Vector2 jitter = Random.insideUnitCircle * 0.3f;
            item.ServerRegurgitate(new Vector3(at.x + jitter.x, item.RestHeight, at.z + jitter.y));
            noEatUntil[item] = Time.time + ignoreDroppedItemSeconds;
        }
        eaten.Clear();
    }

    // If the Glutton disappears (case over, banished) nothing stays swallowed.
    private void ReleaseSwallowedWhereTheyAre()
    {
        foreach (var item in eaten)
            if (item != null && item.IsSpawned)
                item.ServerRegurgitate(item.transform.position);
        eaten.Clear();
    }

    // ---- Stun ----

    private void OnDemonHit(Demon hitDemon, ulong byClient)
    {
        if (hitDemon != demon) return;
        if (State.Value == GluttonState.Stunned || Time.time < stunImmuneUntil) return;

        eatTarget = null;
        chewing = false;

        // A splash while it is carrying something makes it cough the item up right here.
        if (eaten.Count > 0)
        {
            ExpelItems(transform.position + transform.forward * 1.2f);
            CoughRpc();
        }

        SetState(GluttonState.Stunned);
        agent.isStopped = true;
        agent.ResetPath();
        stunUntil = Time.time + stunSeconds;
        stunImmuneUntil = stunUntil + stunImmunity;
    }

    private void TickStunned()
    {
        if (Time.time < stunUntil) return;

        agent.isStopped = false;
        if (TryFindTarget(out PlayerHealth seen))
            StartChase(seen);
        else
            BackToPatrol(null);
    }

    // ---- Senses ----

    private bool IsValidTarget(PlayerHealth p)
    {
        return p != null && p.IsSpawned && p.InCase.Value && !p.IsDowned.Value;
    }

    private bool TryFindTarget(out PlayerHealth best)
    {
        best = null;
        float bestDistance = float.MaxValue;
        foreach (var p in PlayerHealth.All)
        {
            if (!IsValidTarget(p)) continue;
            if (!CanSee(p, sightRange, true)) continue;
            float d = Vector3.Distance(transform.position, p.transform.position);
            if (d < bestDistance) { best = p; bestDistance = d; }
        }
        return best != null;
    }

    private bool CanSee(PlayerHealth p, float range, bool useFieldOfView)
    {
        Vector3 eye = transform.position + Vector3.up * 1.6f;
        Vector3 to = p.transform.position - eye;
        float distance = to.magnitude;
        if (distance > range) return false;

        bool close = distance <= closeSenseRange;
        if (useFieldOfView && !close)
        {
            Vector3 flat = new Vector3(to.x, 0f, to.z);
            if (Vector3.Angle(transform.forward, flat) > fieldOfView * 0.5f) return false;
        }
        return HasLineOfSight(eye, p.transform.position);
    }

    // Walls and furniture block sight; players, items and the Glutton itself do not.
    private static bool HasLineOfSight(Vector3 from, Vector3 to)
    {
        Vector3 direction = to - from;
        float distance = direction.magnitude;
        if (distance < 0.01f) return true;

        int count = Physics.RaycastNonAlloc(from, direction / distance, hitBuffer, distance, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider c = hitBuffer[i].collider;
            if (c.GetComponentInParent<PlayerHealth>() != null) continue;
            if (c.GetComponentInParent<PickupItem>() != null) continue;
            if (c.GetComponentInParent<Demon>() != null) continue;
            return false;
        }
        return true;
    }

    // ---- Movement helpers ----

    private bool GoTo(Vector3 position)
    {
        if (!NavMesh.SamplePosition(position, out NavMeshHit hit, 3f, NavMesh.AllAreas)) return false;
        return agent.SetDestination(hit.position);
    }

    // Asking for a new path every frame can keep the agent from ever finishing one (and it's wasteful),
    // so only re-path when the goal has really moved.
    private void RepathIfNeeded(Vector3 destination)
    {
        if (agent.pathPending) return;
        if (agent.hasPath && FlatDistance(agent.destination, destination) < 0.75f) return;
        GoTo(destination);
    }

    private bool Arrived()
    {
        if (agent.pathPending) return false;
        if (agent.pathStatus == NavMeshPathStatus.PathInvalid) return true;
        return agent.remainingDistance <= agent.stoppingDistance + 0.4f;
    }

    private void FaceToward(Vector3 position)
    {
        Vector3 d = position - transform.position;
        d.y = 0f;
        if (d.sqrMagnitude < 0.001f) return;
        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(d), 10f * Time.deltaTime);
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f; b.y = 0f;
        return Vector3.Distance(a, b);
    }

    // =====================================================================
    //  EVERY MACHINE: animation and sound
    // =====================================================================

    [Rpc(SendTo.Everyone)]
    private void BiteRpc()
    {
        lastBiteTime = Time.time;
        PlayClip(chompClip, 0.9f, Random.Range(0.9f, 1.1f));
    }

    [Rpc(SendTo.Everyone)]
    private void AttackHitRpc()
    {
        PlayClip(chompClip, 1f, 0.7f);
    }

    [Rpc(SendTo.Everyone)]
    private void RumbleRpc()
    {
        PlayClip(growlClip, 0.35f, 0.8f);
    }

    [Rpc(SendTo.Everyone)]
    private void PoopRpc()
    {
        lastPoopTime = Time.time;
        PlayClip(plopClip, 1f, Random.Range(0.9f, 1.1f));
    }

    [Rpc(SendTo.Everyone)]
    private void CoughRpc()
    {
        PlayClip(chompClip, 1f, 1.4f);
    }

    private void OnStateChanged(GluttonState previous, GluttonState current)
    {
        stateStartLocal = Time.time;

        // A full growl when it locks onto someone.
        if (current == GluttonState.Chase && previous != GluttonState.Attack)
            PlayClip(growlClip, 1f, 1f);

        if (current == GluttonState.Flee) PlayClip(chompClip, 0.7f, 0.6f);    // a big gulp
        if (current == GluttonState.Poop) PlayClip(growlClip, 0.3f, 0.6f);    // straining
    }

    private void PlayClip(AudioClip clip, float volume, float pitch)
    {
        if (audioSource == null || clip == null) return;
        audioSource.pitch = pitch;
        audioSource.PlayOneShot(clip, volume);
    }

    private void LateUpdate()
    {
        if (IsSpawned) AnimateVisual();
    }

    // Everything here moves only the "Visual" child, so the collider and navigation stay put.
    private void AnimateVisual()
    {
        if (visual == null) return;
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        Vector3 delta = transform.position - lastPosition;
        lastPosition = transform.position;
        delta.y = 0f;
        smoothSpeed = Mathf.Lerp(smoothSpeed, delta.magnitude / dt, 10f * dt);

        float t = Time.time;
        float inState = t - stateStartLocal;
        float walk = Mathf.Clamp01(smoothSpeed / 2.5f);

        Vector3 pos = Vector3.zero;
        Vector3 euler = Vector3.zero;
        Vector3 scale = Vector3.one;
        float mouthOpen = 0.15f;
        bool angry = false;

        switch (State.Value)
        {
            case GluttonState.Patrol:   // heavy, swaying shuffle
                pos.y = Mathf.Abs(Mathf.Sin(t * 5f)) * 0.08f * walk;
                euler.z = Mathf.Sin(t * 2.5f) * 4f * walk + Mathf.Sin(t * 1.1f) * 1.5f;
                euler.x = Mathf.Sin(t * 0.9f) * 2f;
                mouthOpen = 0.2f + 0.1f * Mathf.Sin(t * 1.7f);
                break;

            case GluttonState.Chase:    // hunched, fast, jaws working
                angry = true;
                pos.y = Mathf.Abs(Mathf.Sin(t * 10f)) * 0.15f;
                euler.x = 14f;
                euler.z = Mathf.Sin(t * 10f) * 6f;
                mouthOpen = 0.55f + 0.2f * Mathf.Sin(t * 14f);
                break;

            case GluttonState.Attack:   // rear back, then lunge
                angry = true;
                if (inState < attackWindup)
                {
                    float w = Mathf.Clamp01(inState / attackWindup);
                    euler.x = -12f * w;
                    pos.z = -0.3f * w;
                    mouthOpen = 0.4f + 0.6f * w;
                }
                else
                {
                    float r = Mathf.Clamp01((inState - attackWindup) / 0.3f);
                    euler.x = Mathf.Lerp(32f, 0f, r);
                    pos.z = Mathf.Lerp(0.9f, 0f, r);
                    mouthOpen = Mathf.Lerp(1f, 0.2f, r);
                }
                break;

            case GluttonState.EatItem:
                if (t - lastBiteTime < 0.6f)   // chewing: snapping jaws, shaking
                {
                    float k = (t - lastBiteTime) / biteInterval;
                    mouthOpen = Mathf.Abs(Mathf.Cos(k * Mathf.PI));
                    euler.x = 20f;
                    euler.z = Mathf.Sin(t * 30f) * 3f;
                    scale = Vector3.one * (1f + 0.04f * Mathf.Sin(t * 30f));
                }
                else                           // sniffing its way over
                {
                    pos.y = Mathf.Abs(Mathf.Sin(t * 6f)) * 0.1f * walk;
                    euler.x = 10f;
                    mouthOpen = 0.35f;
                }
                break;

            case GluttonState.Flee:     // sprinting off with its prize, lips sealed
                pos.y = Mathf.Abs(Mathf.Sin(t * 12f)) * 0.18f;
                euler.x = 20f;
                euler.z = Mathf.Sin(t * 12f) * 7f;
                mouthOpen = 0.05f;
                scale = new Vector3(1.06f, 0.96f, 1.06f);
                break;

            case GluttonState.Poop:     // squat and strain, then pop
            {
                bool expelled = lastPoopTime > stateStartLocal;
                if (!expelled)
                {
                    pos.y = -0.35f;
                    euler.x = -8f;
                    euler.z = Mathf.Sin(t * 28f) * 3.5f;
                    mouthOpen = 0.02f;
                    scale = new Vector3(1.12f, 0.78f, 1.12f);
                }
                else if (t - lastPoopTime < 0.35f)
                {
                    pos.y = 0.15f;
                    mouthOpen = 0.7f;
                    scale = new Vector3(0.95f, 1.1f, 0.95f);
                }
                else
                {
                    mouthOpen = 0.3f;   // relieved
                }
                break;
            }

            case GluttonState.Stunned:  // dazed and wobbling
                euler.x = -18f;
                euler.z = Mathf.Sin(t * 14f) * 9f;
                pos.y = -0.05f;
                mouthOpen = 0.3f;
                scale = new Vector3(1.08f, 0.92f, 1.08f);
                break;
        }

        visual.localPosition = Vector3.Lerp(visual.localPosition, pos, 14f * dt);
        visual.localRotation = Quaternion.Slerp(visual.localRotation, Quaternion.Euler(euler), 14f * dt);
        visual.localScale = Vector3.Lerp(visual.localScale, scale, 14f * dt);

        if (mouth != null)
        {
            Vector3 s = mouthBaseScale;
            s.y = Mathf.Lerp(0.05f, 0.55f, Mathf.Clamp01(mouthOpen));
            mouth.localScale = s;
        }

        if (angry != eyesAngry)
        {
            eyesAngry = angry;
            Material m = angry ? eyeAngry : eyeCalm;
            if (m != null)
            {
                if (eyeLeft != null) eyeLeft.sharedMaterial = m;
                if (eyeRight != null) eyeRight.sharedMaterial = m;
            }
        }
    }

    // ---- Generated sounds (no audio files needed) ----

    // A low, wobbling growl: a rumbling saw wave plus muffled noise.
    private static AudioClip MakeGrowl()
    {
        const int rate = 44100;
        const float seconds = 1.3f;
        int n = (int)(rate * seconds);
        var data = new float[n];
        float phase = 0f, noise = 0f;
        var rng = new System.Random(7);

        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            float freq = 58f + 14f * Mathf.Sin(2f * Mathf.PI * 7f * t) - 12f * t;
            phase += freq / rate;
            float saw = 2f * (phase - Mathf.Floor(phase)) - 1f;
            noise = Mathf.Lerp(noise, (float)(rng.NextDouble() * 2.0 - 1.0), 0.08f);
            float envelope = Mathf.Clamp01(t / 0.12f) * Mathf.Exp(-Mathf.Max(0f, t - 0.5f) * 2.5f);
            data[i] = (saw * 0.5f + noise * 1.4f) * envelope * 0.55f;
        }

        var clip = AudioClip.Create("GluttonGrowl", n, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    // A wet "bloop": a sine sweeping down in pitch with a little squelch on top.
    private static AudioClip MakePlop()
    {
        const int rate = 44100;
        const float seconds = 0.5f;
        int n = (int)(rate * seconds);
        var data = new float[n];
        var rng = new System.Random(23);
        float phase = 0f, noise = 0f;

        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            float freq = Mathf.Lerp(340f, 90f, Mathf.Clamp01(t / 0.18f));
            phase += freq / rate;
            float bloop = Mathf.Sin(2f * Mathf.PI * phase) * Mathf.Exp(-t * 9f) * 0.9f;
            noise = Mathf.Lerp(noise, (float)(rng.NextDouble() * 2.0 - 1.0), 0.2f);
            float squelch = noise * Mathf.Exp(-t * 14f) * 0.8f;
            data[i] = (bloop + squelch) * 0.6f;
        }

        var clip = AudioClip.Create("GluttonPlop", n, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    // A wet snap: a burst of noise over a low thump.
    private static AudioClip MakeChomp()
    {
        const int rate = 44100;
        const float seconds = 0.3f;
        int n = (int)(rate * seconds);
        var data = new float[n];
        var rng = new System.Random(11);

        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            float burst = (float)(rng.NextDouble() * 2.0 - 1.0) * Mathf.Exp(-t * 28f) * 0.7f;
            float thump = Mathf.Sin(2f * Mathf.PI * 105f * t) * Mathf.Exp(-t * 16f) * 0.9f;
            data[i] = (burst + thump) * 0.6f;
        }

        var clip = AudioClip.Create("GluttonChomp", n, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
