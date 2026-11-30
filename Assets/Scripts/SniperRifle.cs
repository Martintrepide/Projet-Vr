using UnityEngine;

// Fusil de précision du joueur : un tir = un ennemi éliminé (casque et gilet compris).
// Tir au coup par coup avec temps de réarmement, petit chargeur, détonation puissante,
// forte vibration et laser de visée rouge quand l'arme est tenue.
public class SniperRifle : Pistol
{
    [Header("Sniper")]
    [Tooltip("Élimine l'ennemi touché en un seul tir, quelle que soit la zone.")]
    [SerializeField] private bool oneShotKill = true;
    [Tooltip("Dégâts si « One Shot Kill » est décoché.")]
    [SerializeField] private float sniperDamage = 120f;
    [SerializeField] private bool useSniperDefaults = true;
    [SerializeField] private bool showLaser = true;
    [SerializeField] private float laserLength = 80f;
    [SerializeField] private Color laserColor = new Color(1f, 0.1f, 0.1f, 0.55f);

    public bool OneShotKill => oneShotKill;
    public float Damage => sniperDamage;

    private LineRenderer laser;
    private Transform laserDot;

    // Utilisé par PlayerSniperSpawner avant l'activation de l'arme.
    public void Configure(Transform spawn)
    {
        bulletSpawn = spawn;
    }

    protected override void Awake()
    {
        if (useSniperDefaults)
        {
            weaponName = "Sniper";
            magazineSize = 5;
            reloadTime = 2.6f;
            fireCooldown = 1.2f;   // réarmement de la culasse
            hitscan = true;
            range = 400f;
            muzzleFlashSize = 0.28f;
            hapticAmplitude = 1f;
            hapticDuration = 0.2f;
        }
        base.Awake();
        if (showLaser) BuildLaser();
    }

    protected override AudioClip DefaultShotSound()
    {
        return HitFeedback.SniperShotClip;
    }

    protected override void Shoot()
    {
        base.Shoot();
        // Traînée épaisse et durable, en plus de celle du tir normal.
        Vector3 end;
        Vector3 normal;
        bool hit = AimPoint(out end, out normal);
        ProceduralFx.Tracer(bulletSpawn.position, end, new Color(1f, 0.95f, 0.8f, 1f), 0.035f, 0.18f);
        if (hit) ProceduralFx.Impact(end, normal);
    }

    // Premier obstacle sur la ligne de tir (ignore l'arme et ce que les tirs ignorent déjà).
    private bool AimPoint(out Vector3 point, out Vector3 normal)
    {
        Vector3 origin = bulletSpawn.position;
        Vector3 dir = bulletSpawn.forward;
        point = origin + dir * laserLength;
        normal = -dir;
        RaycastHit[] hits = Physics.RaycastAll(origin, dir, laserLength, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        bool found = false;
        foreach (RaycastHit h in hits)
        {
            if (h.collider.transform.IsChildOf(transform)) continue;
            if (CombatUtils.IgnoredByShots(h.collider)) continue;
            if (h.distance < best)
            {
                best = h.distance;
                point = h.point;
                normal = h.normal;
                found = true;
            }
        }
        return found;
    }

    private void BuildLaser()
    {
        GameObject go = new GameObject("Laser");
        go.transform.SetParent(transform, false);
        laser = go.AddComponent<LineRenderer>();
        laser.sharedMaterial = ProceduralFx.Material;
        laser.useWorldSpace = true;
        laser.positionCount = 2;
        laser.startWidth = 0.004f;
        laser.endWidth = 0.004f;
        laser.startColor = laserColor;
        laser.endColor = new Color(laserColor.r, laserColor.g, laserColor.b, 0.15f);
        laser.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        laser.receiveShadows = false;
        laser.enabled = false;

        GameObject dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Destroy(dot.GetComponent<Collider>());
        dot.name = "Point laser";
        dot.layer = 2;
        dot.transform.SetParent(transform, false);
        dot.transform.localScale = Vector3.one * 0.02f;
        MeshRenderer r = dot.GetComponent<MeshRenderer>();
        r.sharedMaterial = ProceduralFx.Material;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        laserDot = dot.transform;
        laserDot.gameObject.SetActive(false);
    }

    private void LateUpdate()
    {
        if (laser == null) return;
        bool on = IsHeld;
        laser.enabled = on;
        laserDot.gameObject.SetActive(on);
        if (!on) return;

        Vector3 end, normal;
        bool hit = AimPoint(out end, out normal);
        laser.SetPosition(0, bulletSpawn.position);
        laser.SetPosition(1, end);
        laserDot.gameObject.SetActive(hit);
        if (hit)
        {
            laserDot.position = end + normal * 0.005f;
            // Le point reste visible de loin.
            float d = Vector3.Distance(bulletSpawn.position, end);
            laserDot.localScale = Vector3.one * Mathf.Clamp(d * 0.004f, 0.015f, 0.12f) / Mathf.Max(0.0001f, transform.lossyScale.x);
        }
    }
}
