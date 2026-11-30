using System.Collections.Generic;
using UnityEngine;

// Grenade lancée : rebondit, explose à la fin de la mèche.
// Dégâts selon la distance au point d'explosion (pleins dans le rayon intérieur, puis décroissants),
// réduits derrière un mur. Touche les ennemis, le joueur (s'il est trop près) et pousse les objets physiques.
public class Grenade : MonoBehaviour
{
    public const float DefaultFuse = 3f;

    private float explodeAt;
    private bool exploded;
    private GrenadeSettings settings;
    private Transform ignoreRoot;
    private Light blink;
    private float nextBlink;

    public static Grenade Throw(GameObject visual, Vector3 velocity, Vector3 angularVelocity, float fuse,
                                GrenadeSettings settings, Transform ignoreRoot)
    {
        Grenade g = visual.AddComponent<Grenade>();
        g.settings = settings;
        g.ignoreRoot = ignoreRoot;
        g.explodeAt = Time.time + Mathf.Max(0.2f, fuse);

        SphereCollider col = visual.GetComponent<SphereCollider>();
        if (col == null)
        {
            col = visual.AddComponent<SphereCollider>();
            col.radius = 0.04f;
        }
        col.isTrigger = false;
        col.sharedMaterial = new PhysicsMaterial("Grenade") { bounciness = 0.35f, dynamicFriction = 0.6f, staticFriction = 0.6f };

        Rigidbody rb = visual.GetComponent<Rigidbody>();
        if (rb == null) rb = visual.AddComponent<Rigidbody>();
        rb.isKinematic = false;
        rb.mass = 0.4f;
        rb.linearDamping = 0.05f;
        rb.angularDamping = 0.5f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.linearVelocity = velocity;
        rb.angularVelocity = angularVelocity;

        // Pas de collision avec le joueur qui lance.
        if (ignoreRoot != null)
            foreach (Collider c in ignoreRoot.GetComponentsInChildren<Collider>(true))
                Physics.IgnoreCollision(col, c, true);

        ProceduralFx.AddTrail(visual, new Color(1f, 1f, 1f, 0.35f), 0.03f, 0.25f);

        // Petit voyant rouge qui clignote de plus en plus vite.
        GameObject l = new GameObject("Voyant");
        l.transform.SetParent(visual.transform, false);
        g.blink = l.AddComponent<Light>();
        g.blink.type = LightType.Point;
        g.blink.color = new Color(1f, 0.15f, 0.1f);
        g.blink.range = 1.2f;
        g.blink.intensity = 0f;
        g.blink.shadows = LightShadows.None;
        return g;
    }

    private void Update()
    {
        if (exploded) return;
        float left = explodeAt - Time.time;
        if (left <= 0f)
        {
            Explode(transform.position, settings, ignoreRoot);
            exploded = true;
            Destroy(gameObject);
            return;
        }
        if (blink != null && Time.time >= nextBlink)
        {
            blink.intensity = blink.intensity > 0f ? 0f : 2.5f;
            nextBlink = Time.time + Mathf.Clamp(left * 0.12f, 0.05f, 0.3f);
            if (blink.intensity > 0f) GameSfx.Play(GameSfx.Click, transform.position, 0.35f, 0f, 1f);
        }
    }

    private void OnCollisionEnter(Collision c)
    {
        if (c.relativeVelocity.magnitude > 1.5f)
            GameSfx.Play(GameSfx.Click, transform.position, Mathf.Clamp01(c.relativeVelocity.magnitude / 8f) * 0.6f, 0.3f, 1f);
    }

    // ------------------------------------------------------------------ Explosion

    public static void Explode(Vector3 center, GrenadeSettings s, Transform playerRoot)
    {
        if (s == null) s = new GrenadeSettings();

        // Ennemis touchés (une seule fois chacun).
        HashSet<EnemyAI1> enemies = new HashSet<EnemyAI1>();
        HashSet<Rigidbody> bodies = new HashSet<Rigidbody>();
        foreach (Collider c in Physics.OverlapSphere(center, s.radius, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            EnemyAI1 e = c.GetComponentInParent<EnemyAI1>();
            if (e != null && !e.IsDead) enemies.Add(e);
            if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) bodies.Add(c.attachedRigidbody);
        }
        foreach (EnemyAI1 e in enemies)
        {
            Collider col = e.GetComponent<Collider>();
            Vector3 target = col != null ? col.bounds.center : e.transform.position + Vector3.up;
            Vector3 closest = col != null ? col.ClosestPoint(center) : target;
            float dmg = DamageAt(Vector3.Distance(center, closest), s);
            if (dmg <= 0f) continue;
            if (Blocked(center, target, e.transform)) dmg *= s.behindWallFactor;
            e.TakeExplosionDamage(dmg, center);
        }

        // Le joueur aussi, s'il est trop près.
        Player player = GameManager.Instance != null ? GameManager.Instance.Player : Object.FindAnyObjectByType<Player>();
        if (player != null && !player.IsDead)
        {
            Vector3 head = player.GetHeadPosition();
            Vector3 body = head + Vector3.down * 0.6f;
            float d = Mathf.Min(Vector3.Distance(center, head), Vector3.Distance(center, body));
            float dmg = DamageAt(d, s) * s.playerDamageFactor;
            if (dmg > 0f && Blocked(center, head, player.transform)) dmg *= s.behindWallFactor;
            if (dmg > 0.5f) player.TakeDamage(dmg);
            // Vibration selon la proximité, même sans dégâts.
            float shake = Mathf.Clamp01(1f - d / (s.radius * 2.5f));
            if (shake > 0f) Haptics.Pulse(Hand.Unknown, shake, 0.3f + 0.3f * shake);
        }

        foreach (Rigidbody rb in bodies)
            rb.AddExplosionForce(s.force, center, s.radius, 0.4f, ForceMode.Impulse);

        ExplosionFx.Spawn(center, s.radius);
    }

    private static float DamageAt(float distance, GrenadeSettings s)
    {
        if (distance >= s.radius) return 0f;
        if (distance <= s.innerRadius) return s.maxDamage;
        float k = 1f - (distance - s.innerRadius) / Mathf.Max(0.01f, s.radius - s.innerRadius);
        return s.maxDamage * k * k;  // baisse rapide en s'éloignant
    }

    // Un mur ou un obstacle entre l'explosion et la cible ?
    private static bool Blocked(Vector3 from, Vector3 to, Transform targetRoot)
    {
        from += Vector3.up * 0.15f;
        Vector3 dir = to - from;
        float dist = dir.magnitude;
        if (dist < 0.05f) return false;
        foreach (RaycastHit h in Physics.RaycastAll(from, dir / dist, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            Collider c = h.collider;
            if (targetRoot != null && c.transform.IsChildOf(targetRoot)) continue;
            if (CombatUtils.IgnoredByShots(c)) continue;
            if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue;
            if (c.GetComponentInParent<EnemyAI1>() != null) continue;
            return true;
        }
        return false;
    }
}

[System.Serializable]
public class GrenadeSettings
{
    [Tooltip("Rayon où l'explosion fait des dégâts (m).")]
    public float radius = 7f;
    [Tooltip("Rayon des dégâts maximum (m).")]
    public float innerRadius = 1.5f;
    public float maxDamage = 150f;
    [Tooltip("Part des dégâts reçue par le joueur.")]
    public float playerDamageFactor = 0.5f;
    [Tooltip("Part des dégâts qui passe derrière un mur.")]
    public float behindWallFactor = 0.25f;
    public float force = 6f;
}

// Effet visuel et sonore de l'explosion : flash, boule de feu, débris, fumée.
public class ExplosionFx : MonoBehaviour
{
    static AudioClip boom;
    float born;
    float radius;
    Light flash;
    readonly List<Transform> fire = new List<Transform>();
    readonly List<Material> fireMats = new List<Material>();
    readonly List<Transform> smoke = new List<Transform>();
    readonly List<Material> smokeMats = new List<Material>();
    readonly List<Vector3> smokeVel = new List<Vector3>();

    public static void Spawn(Vector3 pos, float radius)
    {
        GameObject go = new GameObject("Explosion");
        go.transform.position = pos;
        go.AddComponent<ExplosionFx>().Init(radius);
    }

    void Init(float r)
    {
        born = Time.time;
        radius = r;

        flash = gameObject.AddComponent<Light>();
        flash.type = LightType.Point;
        flash.color = new Color(1f, 0.6f, 0.25f);
        flash.intensity = 8f;
        flash.range = r * 2.5f;
        flash.shadows = LightShadows.None;

        Color[] fireColors = { new Color(1f, 0.95f, 0.6f, 1f), new Color(1f, 0.6f, 0.15f, 0.9f), new Color(0.9f, 0.3f, 0.05f, 0.8f) };
        for (int i = 0; i < 3; i++)
            fire.Add(Ball("Feu", fireColors[i], Random.insideUnitSphere * 0.2f, fireMats));
        for (int i = 0; i < 7; i++)
        {
            float g = Random.Range(0.15f, 0.3f);
            smoke.Add(Ball("Fumée", new Color(g, g, g, 0.7f), Random.insideUnitSphere * 0.6f + Vector3.up * 0.3f, smokeMats));
            smokeVel.Add(Vector3.up * Random.Range(0.6f, 1.4f) + Random.insideUnitSphere * 0.5f);
        }

        // Débris lumineux.
        for (int i = 0; i < 14; i++)
        {
            Vector3 d = Random.onUnitSphere;
            d.y = Mathf.Abs(d.y) * 0.8f + 0.1f;
            Vector3 p = transform.position;
            ProceduralFx.Tracer(p, p + d.normalized * Random.Range(1.5f, r * 0.6f), new Color(1f, 0.7f, 0.3f, 1f), 0.03f, Random.Range(0.12f, 0.3f));
        }
        RaycastHit hit;
        if (Physics.Raycast(transform.position + Vector3.up * 0.3f, Vector3.down, out hit, 2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            ProceduralFx.Impact(hit.point, hit.normal);

        if (boom == null) boom = BuildBoom();
        GameSfx.Play(boom, transform.position, 1f, 0.05f, 0.6f);
        Destroy(gameObject, 3f);
    }

    Transform Ball(string name, Color c, Vector3 offset, List<Material> mats)
    {
        GameObject b = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Destroy(b.GetComponent<Collider>());
        b.name = name;
        b.layer = 2;
        b.transform.SetParent(transform, false);
        b.transform.localPosition = offset;
        b.transform.localScale = Vector3.one * 0.2f;
        MeshRenderer r = b.GetComponent<MeshRenderer>();
        Material m = new Material(ProceduralFx.Material);
        m.color = c;
        r.sharedMaterial = m;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mats.Add(m);
        return b.transform;
    }

    void Update()
    {
        float t = Time.time - born;
        if (flash != null) flash.intensity = Mathf.Max(0f, 8f * (1f - t / 0.35f));

        float fireK = Mathf.Clamp01(t / 0.35f);
        for (int i = 0; i < fire.Count; i++)
        {
            float size = Mathf.Lerp(0.3f, radius * (0.45f - i * 0.08f), Mathf.Sqrt(fireK));
            fire[i].localScale = Vector3.one * size;
            Color c = fireMats[i].color;
            c.a = Mathf.Lerp(c.a, 0f, Mathf.Clamp01((t - 0.15f) / 0.3f) * 0.25f);
            fireMats[i].color = c;
            fire[i].gameObject.SetActive(t < 0.6f);
        }
        for (int i = 0; i < smoke.Count; i++)
        {
            smoke[i].localPosition += smokeVel[i] * Time.deltaTime;
            smokeVel[i] *= 1f - Time.deltaTime * 0.8f;
            smoke[i].localScale = Vector3.one * Mathf.Lerp(0.3f, radius * 0.35f, Mathf.Clamp01(t / 1.5f));
            Color c = smokeMats[i].color;
            c.a = Mathf.Lerp(0.7f, 0f, Mathf.Clamp01((t - 0.4f) / 2.2f));
            smokeMats[i].color = c;
        }
    }

    void OnDestroy()
    {
        foreach (Material m in fireMats) if (m != null) Destroy(m);
        foreach (Material m in smokeMats) if (m != null) Destroy(m);
    }

    // Détonation grave avec grondement.
    static AudioClip BuildBoom()
    {
        const int rate = 44100;
        float length = 2.2f;
        int n = (int)(rate * length);
        float[] d = new float[n];
        System.Random rng = new System.Random(5);
        float low = 0f, lower = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / rate;
            float white = (float)(rng.NextDouble() * 2.0 - 1.0);
            low += 0.08f * (white - low);
            lower += 0.02f * (white - lower);
            float crack = white * Mathf.Exp(-60f * t);
            float body = low * 2.5f * Mathf.Exp(-3f * t);
            float rumble = lower * 6f * Mathf.Exp(-1.4f * t);
            float thump = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(70f, 35f, t / length) * t) * Mathf.Exp(-4f * t);
            d[i] = Mathf.Clamp(0.5f * crack + 0.6f * body + 0.5f * rumble + 0.7f * thump, -1f, 1f);
        }
        AudioClip clip = AudioClip.Create("Explosion", n, 1, rate, false);
        clip.SetData(d, 0);
        return clip;
    }
}
