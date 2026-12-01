using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.AI;

// Kits de soins : apparaissent régulièrement à des endroits accessibles de la carte (sur le NavMesh),
// loin du joueur. Le joueur les ramasse en passant dessus (ou en approchant la tête / une main) :
// ils rendent des points de vie. Un kit non ramassé disparaît au bout d'un moment.
// Le spawner se crée tout seul dans une scène qui contient un Player ; on peut aussi le poser à la main.
public class MedkitSpawner : MonoBehaviour
{
    [Header("Apparition")]
    [SerializeField] private float firstSpawnDelay = 10f;
    [SerializeField] private float spawnInterval = 20f;
    [SerializeField] private int maxActiveKits = 3;
    [Tooltip("Durée de vie d'un kit non ramassé (s). 0 = illimitée.")]
    [SerializeField] private float kitLifetime = 60f;
    [SerializeField] private float minDistanceFromPlayer = 4f;
    [SerializeField] private float maxDistanceFromPlayer = 22f;

    [Header("Soin")]
    [SerializeField] private float healAmount = 35f;
    [Tooltip("Distance horizontale (m) entre la tête du joueur et le kit pour le ramasser.")]
    [SerializeField] private float pickupRadius = 0.8f;
    [Tooltip("Distance (m) entre une main et le kit pour le ramasser.")]
    [SerializeField] private float handPickupRadius = 0.35f;
    [Tooltip("Si coché, le kit reste au sol quand les points de vie sont déjà au maximum.")]
    [SerializeField] private bool keepWhenFullHealth = true;

    private class Kit
    {
        public Transform root;
        public Transform visual;
        public Vector3 ground;
        public float bornAt;
    }

    private readonly List<Kit> kits = new List<Kit>();
    private Player player;
    private Transform[] hands = new Transform[0];
    private float nextSpawn;
    private Vector3[] navVertices;
    private int[] navIndices;
    private float[] navAreas;
    private float navTotal;
    private Material whiteMat, redMat;

    // AfterSceneLoad n'est appelé qu'au lancement du jeu : on se réabonne au chargement de scène
    // pour recréer l'objet quand la partie est relancée (rechargement de la scène).
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoCreateOnStart()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        AutoCreate();
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => AutoCreate();

    private static void AutoCreate()
    {
        if (FindAnyObjectByType<MedkitSpawner>() != null) return;
        if (FindAnyObjectByType<Player>() == null) return;
        new GameObject("Medkit Spawner (auto)").AddComponent<MedkitSpawner>();
    }

    private void Start()
    {
        player = FindAnyObjectByType<Player>();
        if (player != null)
        {
            List<Transform> h = new List<Transform>();
            foreach (Transform t in player.GetComponentsInChildren<Transform>(true))
                if (t.name == "Left Controller" || t.name == "Right Controller") h.Add(t);
            hands = h.ToArray();
        }
        if (GameManager.Instance != null) GameManager.Instance.StateChanged += OnStateChanged;
        nextSpawn = Time.time + firstSpawnDelay;
        BuildNavMeshSampler();
    }

    private void OnDestroy()
    {
        if (GameManager.Instance != null) GameManager.Instance.StateChanged -= OnStateChanged;
        if (whiteMat != null) Destroy(whiteMat);
        if (redMat != null) Destroy(redMat);
    }

    private void OnStateChanged(GameState state)
    {
        // Nouvelle partie : on repart sans kit.
        if (state != GameState.GameOver) ClearKits();
        nextSpawn = Time.time + firstSpawnDelay;
    }

    private bool Playing => GameManager.Instance == null || GameManager.Instance.State == GameState.Playing;

    private void Update()
    {
        if (player == null) return;
        float t = Time.time;

        MissionDef mission = GameSession.CurrentMission;
        bool allowed = mission == null || mission.medkits;
        if (Playing && allowed && kits.Count < maxActiveKits && t >= nextSpawn)
        {
            nextSpawn = t + spawnInterval;
            Vector3 pos;
            if (FindSpawnPoint(out pos)) kits.Add(CreateKit(pos));
        }

        Vector3 head = player.GetHeadPosition();
        for (int i = kits.Count - 1; i >= 0; i--)
        {
            Kit k = kits[i];
            if (k.root == null) { kits.RemoveAt(i); continue; }

            // Animation : flotte et tourne.
            k.visual.localPosition = Vector3.up * (0.25f + Mathf.Sin((t - k.bornAt) * 2.5f) * 0.05f);
            k.visual.localRotation = Quaternion.Euler(0f, (t - k.bornAt) * 90f, 0f);

            if (kitLifetime > 0f && t - k.bornAt > kitLifetime)
            {
                Destroy(k.root.gameObject);
                kits.RemoveAt(i);
                continue;
            }

            if (!Playing || player.IsDead) continue;
            if (!IsTouching(k, head)) continue;
            if (player.Health >= player.MaxHealth && keepWhenFullHealth) continue;

            player.Heal(healAmount);
            GameSfx.Play(GameSfx.Reload, k.visual.position, 1f, 0f);
            ProceduralFx.MuzzleFlash(k.visual.position, Vector3.up, 0.4f);
            Destroy(k.root.gameObject);
            kits.RemoveAt(i);
        }
    }

    private bool IsTouching(Kit k, Vector3 head)
    {
        Vector2 d = new Vector2(head.x - k.ground.x, head.z - k.ground.z);
        float above = head.y - k.ground.y;
        if (d.sqrMagnitude <= pickupRadius * pickupRadius && above > -0.2f && above < 2.4f) return true;
        Vector3 c = k.visual.position;
        foreach (Transform h in hands)
            if (h != null && (h.position - c).sqrMagnitude <= handPickupRadius * handPickupRadius) return true;
        return false;
    }

    private void ClearKits()
    {
        foreach (Kit k in kits) if (k.root != null) Destroy(k.root.gameObject);
        kits.Clear();
    }

    // ------------------------------------------------------------------ Emplacements

    private void BuildNavMeshSampler()
    {
        NavMeshTriangulation tri = NavMesh.CalculateTriangulation();
        navVertices = tri.vertices;
        navIndices = tri.indices;
        int n = navIndices != null ? navIndices.Length / 3 : 0;
        navAreas = new float[n];
        navTotal = 0f;
        for (int i = 0; i < n; i++)
        {
            Vector3 a = navVertices[navIndices[i * 3]], b = navVertices[navIndices[i * 3 + 1]], c = navVertices[navIndices[i * 3 + 2]];
            navTotal += Vector3.Cross(b - a, c - a).magnitude * 0.5f;
            navAreas[i] = navTotal;
        }
        if (n == 0) Debug.LogWarning("MedkitSpawner : aucun NavMesh, les kits apparaîtront autour du joueur.", this);
    }

    private bool FindSpawnPoint(out Vector3 pos)
    {
        Vector3 p0 = player.transform.position;
        for (int attempt = 0; attempt < 30; attempt++)
        {
            Vector3 candidate;
            if (navTotal > 0f)
            {
                float r = Random.value * navTotal;
                int i = System.Array.BinarySearch(navAreas, r);
                if (i < 0) i = ~i;
                i = Mathf.Clamp(i, 0, navAreas.Length - 1);
                Vector3 a = navVertices[navIndices[i * 3]], b = navVertices[navIndices[i * 3 + 1]], c = navVertices[navIndices[i * 3 + 2]];
                float u = Random.value, v = Random.value;
                if (u + v > 1f) { u = 1f - u; v = 1f - v; }
                candidate = a + (b - a) * u + (c - a) * v;
            }
            else
            {
                Vector2 rnd = Random.insideUnitCircle.normalized * Random.Range(minDistanceFromPlayer, maxDistanceFromPlayer);
                NavMeshHit hit;
                Vector3 guess = p0 + new Vector3(rnd.x, 0f, rnd.y);
                candidate = NavMesh.SamplePosition(guess, out hit, 3f, NavMesh.AllAreas) ? hit.position : guess;
            }

            Vector3 flat = candidate - p0; flat.y = 0f;
            float dist = flat.magnitude;
            if (dist < minDistanceFromPlayer || dist > maxDistanceFromPlayer) continue;
            bool tooClose = false;
            foreach (Kit k in kits) if (k.root != null && (k.ground - candidate).sqrMagnitude < 4f) tooClose = true;
            if (tooClose) continue;

            pos = candidate;
            return true;
        }
        pos = Vector3.zero;
        return false;
    }

    // ------------------------------------------------------------------ Visuel

    private Kit CreateKit(Vector3 ground)
    {
        if (whiteMat == null) { whiteMat = MakeMaterial(new Color(0.95f, 0.95f, 0.95f)); redMat = MakeMaterial(new Color(0.85f, 0.1f, 0.1f)); }

        GameObject root = new GameObject("Kit de soins");
        root.layer = 2;
        root.transform.SetParent(transform, false);
        root.transform.position = ground;

        Transform visual = new GameObject("Visuel").transform;
        visual.gameObject.layer = 2;
        visual.SetParent(root.transform, false);

        // Boîte blanche + croix rouge sur le dessus et les faces.
        Box(visual, Vector3.zero, new Vector3(0.36f, 0.22f, 0.26f), whiteMat);
        Box(visual, new Vector3(0f, -0.005f, 0f), new Vector3(0.37f, 0.03f, 0.27f), redMat); // bande
        Box(visual, new Vector3(0f, 0.112f, 0f), new Vector3(0.18f, 0.01f, 0.055f), redMat);
        Box(visual, new Vector3(0f, 0.112f, 0f), new Vector3(0.055f, 0.01f, 0.18f), redMat);
        for (int s = -1; s <= 1; s += 2)
        {
            Box(visual, new Vector3(0f, 0.02f, s * 0.132f), new Vector3(0.12f, 0.035f, 0.01f), redMat);
            Box(visual, new Vector3(0f, 0.02f, s * 0.132f), new Vector3(0.035f, 0.12f, 0.01f), redMat);
        }
        Box(visual, new Vector3(0f, 0.13f, 0f), new Vector3(0.12f, 0.025f, 0.03f), whiteMat); // poignée

        // Lumière verte et faisceau pour le repérer de loin.
        Light light = visual.gameObject.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(0.4f, 1f, 0.5f);
        light.intensity = 1.5f;
        light.range = 2.5f;
        light.shadows = LightShadows.None;

        GameObject beam = new GameObject("Faisceau");
        beam.layer = 2;
        beam.transform.SetParent(root.transform, false);
        LineRenderer lr = beam.AddComponent<LineRenderer>();
        lr.sharedMaterial = ProceduralFx.Material;
        lr.useWorldSpace = false;
        lr.positionCount = 2;
        lr.SetPosition(0, Vector3.zero);
        lr.SetPosition(1, Vector3.up * 2f);
        lr.startWidth = 0.1f;
        lr.endWidth = 0.02f;
        lr.startColor = new Color(0.4f, 1f, 0.5f, 0.5f);
        lr.endColor = new Color(0.4f, 1f, 0.5f, 0f);
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;

        return new Kit { root = root.transform, visual = visual, ground = ground, bornAt = Time.time };
    }

    private static void Box(Transform parent, Vector3 pos, Vector3 size, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.layer = 2;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = size;
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
    }

    private static Material MakeMaterial(Color c)
    {
        GameObject tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Material m = new Material(tmp.GetComponent<MeshRenderer>().sharedMaterial);
        Object.DestroyImmediate(tmp);
        m.color = c;
        return m;
    }
}
