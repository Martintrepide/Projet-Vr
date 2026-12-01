using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.AI;

// Caisses de munitions (missions à munitions limitées) : apparaissent de temps en temps sur la carte.
// En passant dessus (ou en la touchant avec une main), chaque arme disponible gagne un chargeur de rechange.
// Le script se crée tout seul dans une scène qui contient un Player.
public class AmmoSupply : MonoBehaviour
{
    [SerializeField] private float firstSpawnDelay = 20f;
    [SerializeField] private float spawnInterval = 30f;
    [SerializeField] private int maxCratesOnMap = 2;
    [SerializeField] private int magazinesPerCrate = 1;
    [SerializeField] private float crateLifetime = 60f;
    [SerializeField] private float pickupRadius = 0.8f;
    [SerializeField] private float handPickupRadius = 0.35f;

    private class Crate { public Transform root, visual; public Vector3 ground; public float born; }
    private readonly List<Crate> crates = new List<Crate>();
    private Player player;
    private readonly Transform[] hands = new Transform[2];
    private float nextSpawn;
    private Vector3[] navV; private int[] navI; private float[] navA; private float navTotal;
    private Material boxMat, stripeMat;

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
        if (FindAnyObjectByType<AmmoSupply>() != null) return;
        if (FindAnyObjectByType<Player>() == null) return;
        new GameObject("Ammo Supply (auto)").AddComponent<AmmoSupply>();
    }

    private void Start()
    {
        player = FindAnyObjectByType<Player>();
        if (GameManager.Instance != null) GameManager.Instance.StateChanged += OnStateChanged;
        nextSpawn = Time.time + firstSpawnDelay;
        NavMeshTriangulation tri = NavMesh.CalculateTriangulation();
        navV = tri.vertices; navI = tri.indices;
        int n = navI != null ? navI.Length / 3 : 0;
        navA = new float[n];
        for (int i = 0; i < n; i++)
        {
            Vector3 a = navV[navI[i * 3]], b = navV[navI[i * 3 + 1]], c = navV[navI[i * 3 + 2]];
            navTotal += Vector3.Cross(b - a, c - a).magnitude * 0.5f;
            navA[i] = navTotal;
        }
    }

    private void OnDestroy()
    {
        if (GameManager.Instance != null) GameManager.Instance.StateChanged -= OnStateChanged;
        if (boxMat != null) Destroy(boxMat);
        if (stripeMat != null) Destroy(stripeMat);
    }

    private void OnStateChanged(GameState s)
    {
        if (s != GameState.GameOver) Clear();
        nextSpawn = Time.time + firstSpawnDelay;
    }

    private static bool Active()
    {
        MissionDef m = GameSession.CurrentMission;
        bool playing = GameManager.Instance == null || GameManager.Instance.State == GameState.Playing;
        return playing && m != null && m.spareMagazines >= 0 && m.ammoPickups;
    }

    private void Update()
    {
        if (player == null) return;
        float t = Time.time;
        if (Active() && crates.Count < maxCratesOnMap && t >= nextSpawn)
        {
            nextSpawn = t + spawnInterval;
            Vector3 p;
            if (FindPoint(out p)) crates.Add(Create(p));
        }

        Vector3 head = player.GetHeadPosition();
        for (int i = crates.Count - 1; i >= 0; i--)
        {
            Crate c = crates[i];
            if (c.root == null) { crates.RemoveAt(i); continue; }
            c.visual.localPosition = Vector3.up * (0.18f + Mathf.Sin((t - c.born) * 2f) * 0.04f);
            c.visual.localRotation = Quaternion.Euler(0f, (t - c.born) * 60f, 0f);
            if (crateLifetime > 0f && t - c.born > crateLifetime) { Destroy(c.root.gameObject); crates.RemoveAt(i); continue; }
            if (!Active() || player.IsDead || !Touching(c, head)) continue;

            int given = 0;
            foreach (Weapon w in FindObjectsByType<Weapon>(FindObjectsSortMode.None))
                if (!w.HasUnlimitedAmmo) { w.AddMagazines(magazinesPerCrate); given++; }
            if (given == 0) continue;
            GameSfx.Play(GameSfx.Reload, c.visual.position, 1f, 0f, 0f);
            Haptics.Pulse(Hand.Unknown, 0.35f, 0.06f);
            HitFeedback.Popup("+ MUNITIONS", c.visual.position + Vector3.up * 0.3f, new Color(1f, 0.85f, 0.3f), 0.8f);
            Destroy(c.root.gameObject);
            crates.RemoveAt(i);
        }
    }

    private bool Touching(Crate c, Vector3 head)
    {
        Vector2 d = new Vector2(head.x - c.ground.x, head.z - c.ground.z);
        float above = head.y - c.ground.y;
        if (d.sqrMagnitude <= pickupRadius * pickupRadius && above > -0.2f && above < 2.4f) return true;
        for (int i = 0; i < 2; i++)
        {
            if (hands[i] == null)
            {
                GameObject h = GameObject.Find(i == 0 ? "Left Controller" : "Right Controller");
                if (h != null) hands[i] = h.transform;
            }
            if (hands[i] != null && (hands[i].position - c.visual.position).sqrMagnitude <= handPickupRadius * handPickupRadius) return true;
        }
        return false;
    }

    private void Clear()
    {
        foreach (Crate c in crates) if (c.root != null) Destroy(c.root.gameObject);
        crates.Clear();
    }

    private bool FindPoint(out Vector3 pos)
    {
        Vector3 p0 = player.transform.position;
        for (int attempt = 0; attempt < 30 && navTotal > 0f; attempt++)
        {
            int i = System.Array.BinarySearch(navA, Random.value * navTotal);
            if (i < 0) i = ~i;
            i = Mathf.Clamp(i, 0, navA.Length - 1);
            Vector3 a = navV[navI[i * 3]], b = navV[navI[i * 3 + 1]], c = navV[navI[i * 3 + 2]];
            float u = Random.value, v = Random.value;
            if (u + v > 1f) { u = 1f - u; v = 1f - v; }
            Vector3 q = a + (b - a) * u + (c - a) * v;
            Vector3 flat = q - p0; flat.y = 0f;
            if (flat.magnitude < 5f || flat.magnitude > 22f) continue;
            pos = q;
            return true;
        }
        pos = Vector3.zero;
        return false;
    }

    // Caisse kaki avec bandes jaunes, lumière et faisceau jaunes.
    private Crate Create(Vector3 ground)
    {
        if (boxMat == null) { boxMat = Mat(new Color(0.3f, 0.33f, 0.18f)); stripeMat = Mat(new Color(0.95f, 0.75f, 0.15f)); }
        GameObject root = new GameObject("Caisse de munitions");
        root.layer = 2;
        root.transform.SetParent(transform, false);
        root.transform.position = ground;
        Transform visual = new GameObject("Visuel").transform;
        visual.gameObject.layer = 2;
        visual.SetParent(root.transform, false);
        Box(visual, Vector3.zero, new Vector3(0.42f, 0.22f, 0.26f), boxMat);
        Box(visual, new Vector3(0f, 0.115f, 0f), new Vector3(0.44f, 0.02f, 0.28f), boxMat);    // couvercle
        Box(visual, new Vector3(0f, 0.02f, 0.132f), new Vector3(0.34f, 0.05f, 0.01f), stripeMat);
        Box(visual, new Vector3(0f, 0.02f, -0.132f), new Vector3(0.34f, 0.05f, 0.01f), stripeMat);
        Box(visual, new Vector3(0f, 0.135f, 0f), new Vector3(0.1f, 0.02f, 0.03f), stripeMat);   // poignée

        Light l = visual.gameObject.AddComponent<Light>();
        l.type = LightType.Point;
        l.color = new Color(1f, 0.85f, 0.3f);
        l.intensity = 1.3f;
        l.range = 2.2f;
        l.shadows = LightShadows.None;

        GameObject beam = new GameObject("Faisceau");
        beam.transform.SetParent(root.transform, false);
        LineRenderer lr = beam.AddComponent<LineRenderer>();
        lr.sharedMaterial = ProceduralFx.Material;
        lr.useWorldSpace = false;
        lr.positionCount = 2;
        lr.SetPosition(0, Vector3.zero);
        lr.SetPosition(1, Vector3.up * 1.8f);
        lr.startWidth = 0.09f;
        lr.endWidth = 0.02f;
        lr.startColor = new Color(1f, 0.85f, 0.3f, 0.5f);
        lr.endColor = new Color(1f, 0.85f, 0.3f, 0f);
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return new Crate { root = root.transform, visual = visual, ground = ground, born = Time.time };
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

    private static Material Mat(Color c)
    {
        GameObject tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Material m = new Material(tmp.GetComponent<MeshRenderer>().sharedMaterial);
        Object.DestroyImmediate(tmp);
        m.color = c;
        return m;
    }
}
