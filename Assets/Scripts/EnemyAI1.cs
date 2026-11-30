using System;
using System.Collections;
using UnityEngine;
using UnityEngine.AI;

// IA ennemie : rejoint un point de couverture, s'y abrite, puis tire en rafales sur le joueur.
// Fonctionne avec ou sans Animator Controller :
// - avec contrôleur : déclencheurs Run / Crouch / Shoot, et Shoot() appelé par un Animation Event ;
// - sans contrôleur : les tirs sont cadencés par le script (shotInterval).
[RequireComponent(typeof(NavMeshAgent))]
public class EnemyAI1 : MonoBehaviour, ITakeDamage
{
    const string RUN_TRIGGER = "Run";
    const string CROUCH_TRIGGER = "Crouch";
    const string SHOOT_TRIGGER = "Shoot";

    [SerializeField] private float startingHealth = 100f;
    [SerializeField] private float minTimeUnderCover = 2f;
    [SerializeField] private float maxTimeUnderCover = 4f;
    [SerializeField] private int minShotsToTake = 3;
    [SerializeField] private int maxShotsToTake = 6;
    [SerializeField] private float rotationSpeed = 240f;
    [SerializeField] private float damage = 8f;
    [Range(0, 100)]
    [SerializeField] private float shootingAccuracy = 35f;

    [SerializeField] private Transform shootingPosition;
    [SerializeField] private ParticleSystem bloodSplatterFX;

    [Header("Ajouts")]
    [SerializeField] private float shotInterval = 0.5f;
    [SerializeField] private GameObject muzzleFlashFX;
    [SerializeField] private bool showTracers = true;
    [SerializeField] private int scoreValue = 100;

    [Header("Dégâts reçus")]
    [Tooltip("Multiplicateur des dégâts quand la balle touche la tête.")]
    [SerializeField] private float headshotMultiplier = 2f;
    [Tooltip("Hauteur (m) sous l'os de la tête à partir de laquelle un impact compte comme tir à la tête.")]
    [SerializeField] private float headZoneBelowHeadBone = 0.06f;

    [Header("Protections")]
    [Tooltip("Casques et gilets pare-balles tirés au hasard (réglages sur le composant Enemy Armor).")]
    [SerializeField] private bool useArmor = true;

    [Header("Arme")]
    [Tooltip("Si coché, dégâts / précision / cadence viennent de l'arme tirée au hasard (EnemyAnimation).")]
    [SerializeField] private bool useWeaponStats = true;

    public event Action<EnemyAI1> Died;
    // Fourni par le spawner : renvoie un nouvel abri d'où le joueur est visible.
    public Func<EnemyAI1, Transform> CoverProvider;
    public int ScoreValue => scoreValue;
    public bool IsDead { get; private set; }
    public bool IsBoss { get; private set; }

    private bool isShooting;
    private bool reachedCover;
    private int currentShotsTaken;
    private int currentMaxShotsToTake;
    private NavMeshAgent agent;
    private Player player;
    private Transform occupiedCoverSpot;
    private Animator animator;
    private bool hasAnimController;
    private Coroutine combatRoutine;
    private Collider[] ownColliders;
    private int blockedShots;
    private EnemyAnimation anim; // animation procédurale (marche, abri, visée, recul)
    private EnemyWeaponProfile weaponProfile;
    private Transform headBone;
    private EnemyArmor armor;

    private float _health;
    public float health
    {
        get { return _health; }
        set { _health = Mathf.Clamp(value, 0, startingHealth); }
    }

    public Transform CoverSpot => occupiedCoverSpot;

    private void Awake()
    {
        animator = GetComponentInChildren<Animator>();
        hasAnimController = animator != null && animator.runtimeAnimatorController != null;
        if (!hasAnimController)
        {
            anim = GetComponent<EnemyAnimation>();
            if (anim == null) anim = gameObject.AddComponent<EnemyAnimation>();
            anim.EnsureInitialized();
            weaponProfile = anim.CurrentWeapon;
            if (useWeaponStats && weaponProfile != null)
            {
                damage = weaponProfile.damage;
                shootingAccuracy = weaponProfile.accuracy;
                shotInterval = Mathf.Max(0.05f, weaponProfile.shotInterval);
                minShotsToTake = Mathf.Max(1, weaponProfile.minShots);
                maxShotsToTake = Mathf.Max(minShotsToTake, weaponProfile.maxShots);
            }
            headBone = anim.HeadBone;
        }
        if (headBone == null && animator != null && animator.isHuman)
            headBone = animator.GetBoneTransform(HumanBodyBones.Head);
        agent = GetComponent<NavMeshAgent>();
        ownColliders = GetComponentsInChildren<Collider>();
        if (startingHealth <= 0f) startingHealth = 100f;
        _health = startingHealth;
        if (shootingPosition == null)
        {
            GameObject sp = new GameObject("ShootingPosition (auto)");
            sp.transform.SetParent(transform, false);
            sp.transform.localPosition = new Vector3(0.25f, 1.4f, 0.5f);
            shootingPosition = sp.transform;
        }
        SetTrigger(RUN_TRIGGER);
    }

    private void Start()
    {
        // Protections : construites ici (après le réglage de la vague par le spawner), en pose de référence.
        if (useArmor && anim != null && anim.enabled)
        {
            armor = GetComponent<EnemyArmor>();
            if (armor == null) armor = gameObject.AddComponent<EnemyArmor>();
            int wave = GameManager.Instance != null ? Mathf.Max(0, GameManager.Instance.Wave - 1) : 0;
            armor.Init(anim, wave);
        }

        // Ennemi placé à la main dans la scène, sans passer par le spawner.
        if (player == null)
        {
            Player p = FindAnyObjectByType<Player>();
            if (p != null)
            {
                GameObject spot = new GameObject(name + " Cover (auto)");
                spot.transform.position = transform.position;
                Init(p, spot.transform);
            }
        }
    }

    public void Init(Player player, Transform coverSpot)
    {
        occupiedCoverSpot = coverSpot;
        this.player = player;
        EnsureOnNavMesh();
        GetToCover();
    }

    // Applique la difficulté de la vague (appelé par le spawner).
    public void ScaleDifficulty(float damageMultiplier, float accuracyBonus)
    {
        damage *= damageMultiplier;
        shootingAccuracy = Mathf.Clamp(shootingAccuracy + accuracyBonus, 0f, 95f);
    }

    // Vie des ennemis réglée par la mission ou le mode personnalisé.
    public void MultiplyHealth(float multiplier)
    {
        startingHealth = Mathf.Max(1f, startingHealth * Mathf.Max(0.05f, multiplier));
        _health = startingHealth;
    }

    // Chef de mission : rapporte plus de points.
    public void MakeBoss()
    {
        IsBoss = true;
        scoreValue *= 5;
    }

    private void EnsureOnNavMesh()
    {
        if (agent.isOnNavMesh) return;
        NavMeshHit hit;
        if (NavMesh.SamplePosition(transform.position, out hit, 5f, NavMesh.AllAreas))
            agent.Warp(hit.position);
        else
            Debug.LogWarning(name + " : aucun NavMesh à proximité. Lancez VR Shooter > Configurer la scène.", this);
    }

    private void GetToCover()
    {
        if (!agent.isOnNavMesh || occupiedCoverSpot == null) return;
        reachedCover = false;
        agent.isStopped = false;
        if (anim != null) anim.SetPose(false, false);
        agent.SetDestination(occupiedCoverSpot.position);
    }

    private void Update()
    {
        if (IsDead || player == null) return;

        if (!reachedCover && agent.isOnNavMesh && !agent.pathPending)
        {
            bool arrived = agent.remainingDistance <= agent.stoppingDistance + 0.3f;
            bool stuck = agent.hasPath == false && agent.velocity.sqrMagnitude < 0.01f;
            if (arrived || stuck)
            {
                reachedCover = true;
                agent.isStopped = true;
                combatRoutine = StartCoroutine(InitializeShootingCO());
            }
        }

        if (isShooting || reachedCover)
            RotateTowardsPlayer();
    }

    private IEnumerator InitializeShootingCO()
    {
        while (!IsDead)
        {
            HideBehindCover();
            yield return new WaitForSeconds(UnityEngine.Random.Range(minTimeUnderCover, maxTimeUnderCover));
            StartShooting();

            if (hasAnimController)
                yield break; // la suite est pilotée par les Animation Events (Shoot)

            // Laisse le temps à l'ennemi de se relever et d'épauler avant le premier tir.
            if (anim != null && anim.enabled)
                yield return new WaitForSeconds(anim.RaiseTime);

            for (int i = 0; i < currentMaxShotsToTake && !IsDead; i++)
            {
                FireAtPlayer();
                yield return new WaitForSeconds(shotInterval * UnityEngine.Random.Range(0.8f, 1.2f));
            }
            isShooting = false;
        }
    }

    private void HideBehindCover()
    {
        isShooting = false;
        SetTrigger(CROUCH_TRIGGER);
        if (anim != null) anim.SetPose(true, false);
    }

    private void StartShooting()
    {
        isShooting = true;
        currentMaxShotsToTake = UnityEngine.Random.Range(minShotsToTake, maxShotsToTake + 1);
        currentShotsTaken = 0;
        SetTrigger(SHOOT_TRIGGER);
        if (anim != null) anim.SetPose(false, true);
    }

    // Appelé par un Animation Event quand un contrôleur d'animation est utilisé.
    public void Shoot()
    {
        if (IsDead) return;
        FireAtPlayer();
        currentShotsTaken++;
        if (hasAnimController && currentShotsTaken >= currentMaxShotsToTake)
            combatRoutine = StartCoroutine(InitializeShootingCO());
    }

    private void FireAtPlayer()
    {
        if (player == null || player.IsDead) return;
        if (GameManager.Instance != null && GameManager.Instance.State != GameState.Playing) return;

        // Le tir part du bout du canon de l'arme tenue (sinon du point de tir fixe).
        Vector3 origin = (anim != null && anim.enabled && anim.Muzzle != null)
            ? anim.Muzzle.position : shootingPosition.position;
        Vector3 target = player.GetHeadPosition() + Vector3.down * 0.25f;

        // Pas de ligne de vue : pas de tir. Après plusieurs essais, l'ennemi change d'abri.
        if (!CombatUtils.HasLineOfSight(origin, target, transform))
        {
            blockedShots++;
            if (blockedShots >= 3)
            {
                blockedShots = 0;
                Relocate();
            }
            return;
        }
        blockedShots = 0;
        if (anim != null) anim.OnShot(); // recul de l'arme

        bool hit = UnityEngine.Random.Range(0f, 100f) < shootingAccuracy;
        if (hit)
        {
            float dmg = damage;
            // Pompe : moins de dégâts de loin.
            if (weaponProfile != null && weaponProfile.falloffDistance > 0f)
            {
                float dist = Vector3.Distance(origin, target);
                dmg *= Mathf.Clamp(weaponProfile.falloffDistance / Mathf.Max(0.1f, dist), 0.3f, 1f);
            }
            player.TakeDamage(dmg);
        }

        // Tir raté : la balle part à côté de la tête et s'arrête sur le premier obstacle.
        Vector3 end = target;
        if (!hit)
        {
            Vector3 dir = (target - origin).normalized;
            Vector3 missDir = (dir + UnityEngine.Random.insideUnitSphere * 0.08f).normalized;
            end = origin + missDir * 60f;
            RaycastHit obstacle;
            if (CombatUtils.FirstObstacle(origin, end, transform, out obstacle))
            {
                end = obstacle.point;
                ProceduralFx.Impact(obstacle.point, obstacle.normal);
            }
        }

        Vector3 toTarget = target - origin;
        int pellets = weaponProfile != null ? Mathf.Max(1, weaponProfile.pellets) : 1;
        float tracerWidth = weaponProfile != null ? weaponProfile.tracerWidth : 0.02f;
        EnemyShotSound sound = weaponProfile != null ? weaponProfile.sound : EnemyShotSound.Fusil;

        ProceduralFx.MuzzleFlash(origin, toTarget.normalized, sound == EnemyShotSound.Fusil ? 0.15f : 0.22f);
        if (muzzleFlashFX != null)
            Destroy(Instantiate(muzzleFlashFX, origin, Quaternion.LookRotation(toTarget)), 1f);
        if (sound == EnemyShotSound.Pompe) GameSfx.Play(GameSfx.Shotgun, origin, 0.9f);
        else if (sound == EnemyShotSound.Lourd) GameSfx.Play(GameSfx.Gunshot, origin, 1f, 0.03f);
        else GameSfx.Play(GameSfx.EnemyShot, origin, 0.8f);

        if (showTracers)
        {
            Color tracerColor = new Color(1f, 0.6f, 0.25f, 1f);
            ProceduralFx.Tracer(origin, end, tracerColor, tracerWidth, 0.07f);
            // Plombs supplémentaires du fusil à pompe (visuels).
            for (int i = 1; i < pellets; i++)
            {
                Vector3 d = Quaternion.AngleAxis(UnityEngine.Random.Range(-1f, 1f) * weaponProfile.pelletSpread, Vector3.up)
                          * Quaternion.AngleAxis(UnityEngine.Random.Range(-1f, 1f) * weaponProfile.pelletSpread, Vector3.Cross(toTarget, Vector3.up).normalized)
                          * toTarget.normalized;
                Vector3 pelletEnd = origin + d * 40f;
                RaycastHit pelletHit;
                if (CombatUtils.FirstObstacle(origin, pelletEnd, transform, out pelletHit))
                {
                    pelletEnd = pelletHit.point;
                    ProceduralFx.Impact(pelletHit.point, pelletHit.normal);
                }
                ProceduralFx.Tracer(origin, pelletEnd, tracerColor, tracerWidth, 0.06f);
            }
        }
    }

    // Change d'abri (ou se rapproche du joueur si aucun abri n'est disponible).
    private void Relocate()
    {
        if (IsDead || !agent.isOnNavMesh) return;
        Transform next = CoverProvider != null ? CoverProvider(this) : null;
        if (next != null)
        {
            occupiedCoverSpot = next;
        }
        else
        {
            Vector3 toward = Vector3.Lerp(transform.position, player.transform.position, 0.4f);
            NavMeshHit hit;
            if (!NavMesh.SamplePosition(toward, out hit, 4f, NavMesh.AllAreas)) return;
            if (occupiedCoverSpot == null) occupiedCoverSpot = new GameObject(name + " Cover (auto)").transform;
            occupiedCoverSpot.position = hit.position;
        }
        if (combatRoutine != null) StopCoroutine(combatRoutine);
        isShooting = false;
        SetTrigger(RUN_TRIGGER);
        GetToCover();
    }

    private void RotateTowardsPlayer()
    {
        Vector3 direction = player.GetHeadPosition() - transform.position;
        direction.y = 0;
        if (direction.sqrMagnitude < 0.0001f) return;
        Quaternion rotation = Quaternion.LookRotation(direction);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, rotation, rotationSpeed * Time.deltaTime);
    }

    public void TakeDamage(Weapon weapon, Projectile projectile, Vector3 contactPoint)
    {
        if (IsDead) return;
        float dmg = weapon != null ? weapon.GetDamage() : 25f;
        bool headshot = IsHeadshot(contactPoint);
        SniperRifle sniper = weapon as SniperRifle;
        bool armored = false;

        if (sniper != null && sniper.OneShotKill)
        {
            // Sniper du joueur : élimination directe, protections comprises.
            dmg = health + 1f;
        }
        else
        {
            if (sniper != null) dmg = sniper.Damage;
            if (headshot) dmg *= headshotMultiplier;
            armored = armor != null && (headshot ? armor.HasHelmet : armor.HasVest);
            if (armor != null) dmg = armor.Absorb(dmg, headshot, contactPoint, weapon);
        }
        health -= dmg;
        bool killed = health <= 0f;

        Vector3 from = weapon != null ? weapon.transform.position : contactPoint - transform.forward;
        Vector3 shotDir = (contactPoint - from).normalized;
        ProceduralFx.Blood(contactPoint, from - contactPoint);
        if (headshot && !armored)
        {
            // Tir à la tête bien marqué : gerbe de sang, tête projetée, son, vibration et texte.
            ProceduralFx.Blood(contactPoint + Vector3.up * 0.05f, from - contactPoint);
            ProceduralFx.Blood(contactPoint, shotDir);
            ProceduralFx.Blood(contactPoint + shotDir * 0.1f, shotDir + Vector3.up * 0.3f);
            if (anim != null) anim.HeadHit(shotDir, 1f);
            HitFeedback.Headshot(contactPoint, weapon, killed);
        }
        else if (!armored)
        {
            HitFeedback.BodyHit(contactPoint, weapon, killed);
        }
        if (bloodSplatterFX != null)
        {
            ParticleSystem effect = Instantiate(bloodSplatterFX, contactPoint, Quaternion.LookRotation(from - contactPoint));
            effect.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ParticleSystem.MainModule main = effect.main;
            main.startDelay = 0f;               // pas de délai avant l'apparition du sang
            effect.Play(true);
            Destroy(effect.gameObject, 2f);
        }

        if (killed)
            Die();
    }

    // Dégâts d'explosion (grenade) : déjà calculés selon la distance ; le gilet en absorbe une partie.
    public void TakeExplosionDamage(float damageAmount, Vector3 explosionCenter)
    {
        if (IsDead || damageAmount <= 0f) return;
        Vector3 chest = transform.position + transform.up * 1.2f;
        Vector3 dir = chest - explosionCenter;
        dir.y = Mathf.Max(0f, dir.y);
        float dmg = damageAmount;
        if (armor != null) dmg = armor.Absorb(dmg, false, chest, null);
        health -= dmg;
        bool killed = health <= 0f;

        ProceduralFx.Blood(chest, -dir);
        ProceduralFx.Blood(chest + Vector3.up * 0.2f, -dir);
        if (anim != null) anim.HeadHit(dir.normalized, Mathf.Clamp01(damageAmount / 60f));
        HitFeedback.BodyHit(chest, null, killed);
        if (killed)
        {
            HitFeedback.Popup("EXPLOSÉ !", chest + Vector3.up * 0.6f, new Color(1f, 0.6f, 0.2f), 1f);
            Die();
        }
    }

    // Impact au niveau de la tête (au-dessus de la base du crâne).
    private bool IsHeadshot(Vector3 contactPoint)
    {
        if (headBone == null) return false;
        return Vector3.Dot(contactPoint - headBone.position, transform.up) > -headZoneBelowHeadBone;
    }

    private void Die()
    {
        IsDead = true;
        isShooting = false;
        if (anim != null) anim.OnDeath();
        StopAllCoroutines();
        if (agent.isOnNavMesh) agent.isStopped = true;
        agent.enabled = false;
        foreach (Collider c in ownColliders) c.enabled = false;
        if (animator != null) animator.enabled = false;
        Died?.Invoke(this);
        StartCoroutine(FallCO());
    }

    private IEnumerator FallCO()
    {
        Quaternion start = transform.rotation;
        Quaternion end = start * Quaternion.Euler(-90f, 0f, 0f);
        float t = 0f;
        while (t < 1f)
        {
            t += Time.deltaTime / 0.35f;
            transform.rotation = Quaternion.Slerp(start, end, t);
            yield return null;
        }
        yield return new WaitForSeconds(2f);
        Destroy(gameObject);
    }

    private void SetTrigger(string trigger)
    {
        if (hasAnimController)
            animator.SetTrigger(trigger);
    }
}
