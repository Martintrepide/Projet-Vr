using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.AI;
using UnityEngine.InputSystem;

// Grenades du joueur :
// - des grenades à ramasser apparaissent sur la carte (passer dessus ou les toucher avec une main) ;
// - elles vont dans un stock (affiché au poignet) ;
// - appuyer sur B (main droite) ou Y (main gauche) : une grenade apparaît dans la main, dégoupillée ;
// - relâcher le bouton en faisant le geste du lancer : la grenade part avec la vitesse de la main
//   et explose après la mèche (3 s par défaut).
// Au clavier (tests sans casque) : G lance une grenade devant la caméra.
// Le script se crée tout seul dans une scène qui contient un Player.
public class GrenadeSystem : MonoBehaviour
{
    public static GrenadeSystem Instance { get; private set; }

    [Header("Stock")]
    [SerializeField] private int maxCarried = 5;
    [Tooltip("Grenades au début d'une partie en mode Vagues.")]
    [SerializeField] private int startGrenades = 2;

    [Header("Lancer")]
    [SerializeField] private float fuseTime = Grenade.DefaultFuse;
    [Tooltip("Amplifie la vitesse de la main au lancer (les lancers en VR sont souvent un peu mous).")]
    [SerializeField] private float throwBoost = 1.6f;
    [SerializeField] private float maxThrowSpeed = 22f;
    [SerializeField] private GrenadeSettings explosion = new GrenadeSettings();

    [Header("Grenades sur la carte")]
    [SerializeField] private int maxPickupsOnMap = 4;
    [SerializeField] private float pickupRespawnInterval = 25f;
    [SerializeField] private float pickupRadius = 0.8f;
    [SerializeField] private float handPickupRadius = 0.3f;

    public int Count { get; private set; }
    public int MaxCarried => maxCarried;
    public bool Enabled => SessionAllows();

    private Player player;
    private readonly Transform[] hands = new Transform[2];
    private readonly GameObject[] held = new GameObject[2];
    private readonly Queue<Vector3>[] history = { new Queue<Vector3>(), new Queue<Vector3>() };
    private readonly Queue<float>[] historyTime = { new Queue<float>(), new Queue<float>() };
    private InputAction[] buttons = new InputAction[2];
    private InputAction keyboardThrow;

    private class Pickup { public Transform root; public Transform visual; public Vector3 ground; public float born; }
    private readonly List<Pickup> pickups = new List<Pickup>();
    private float nextPickupSpawn;
    private Vector3[] navV; private int[] navI; private float[] navA; private float navTotal;
    private static Material bodyMat, metalMat;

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
        if (FindAnyObjectByType<GrenadeSystem>() != null) return;
        if (FindAnyObjectByType<Player>() == null) return;
        new GameObject("Grenade System (auto)").AddComponent<GrenadeSystem>();
    }

    private void Awake()
    {
        Instance = this;
        buttons[0] = new InputAction("GrenadeLeft", InputActionType.Button, "<XRController>{LeftHand}/{SecondaryButton}");
        buttons[1] = new InputAction("GrenadeRight", InputActionType.Button, "<XRController>{RightHand}/{SecondaryButton}");
        for (int i = 0; i < 2; i++)
        {
            int hand = i;
            buttons[i].started += _ => Arm(hand);
            buttons[i].canceled += _ => Release(hand);
            buttons[i].Enable();
        }
        keyboardThrow = new InputAction("GrenadeKey", InputActionType.Button, "<Keyboard>/g");
        keyboardThrow.performed += _ => KeyboardThrow();
        keyboardThrow.Enable();
    }

    private void Start()
    {
        player = FindAnyObjectByType<Player>();
        if (GameManager.Instance != null) GameManager.Instance.StateChanged += OnStateChanged;
        BuildNavSampler();
        ResetForNewGame();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        foreach (InputAction a in buttons) a?.Dispose();
        keyboardThrow?.Dispose();
        if (GameManager.Instance != null) GameManager.Instance.StateChanged -= OnStateChanged;
    }

    private void OnStateChanged(GameState s)
    {
        if (s == GameState.Playing) ResetForNewGame();
        else
        {
            for (int i = 0; i < 2; i++) DropHeld(i);
            if (s == GameState.Menu) ClearPickups();
        }
    }

    private void ResetForNewGame()
    {
        ClearPickups();
        MissionDef m = GameSession.CurrentMission;
        Count = !SessionAllows() ? 0 : Mathf.Min(maxCarried, m != null ? m.startGrenades : startGrenades);
        nextPickupSpawn = Time.time + 8f;
    }

    private static bool SessionAllows()
    {
        MissionDef m = GameSession.CurrentMission;
        return m == null || m.grenades;
    }

    private bool Playing => GameManager.Instance == null || GameManager.Instance.State == GameState.Playing;

    // ------------------------------------------------------------------ Lancer

    private void Arm(int hand)
    {
        if (!Playing || Count <= 0 || held[hand] != null || player == null || player.IsDead) return;
        Transform h = Hand(hand);
        if (h == null) return;
        Count--;
        GameObject g = BuildGrenadeVisual(true);
        g.transform.SetParent(h, false);
        g.transform.localPosition = new Vector3(0f, -0.02f, 0.06f);
        g.transform.localRotation = Quaternion.identity;
        held[hand] = g;
        history[hand].Clear();
        historyTime[hand].Clear();
        // Dégoupillage : clic métallique et petite vibration.
        GameSfx.Play(GameSfx.Reload, h.position, 0.8f, 0f, 0f);
        Haptics.Pulse(hand == 0 ? global::Hand.Left : global::Hand.Right, 0.4f, 0.06f);
    }

    private void Release(int hand)
    {
        GameObject g = held[hand];
        if (g == null) return;
        held[hand] = null;
        Vector3 vel = HandVelocity(hand) * throwBoost;
        if (vel.magnitude > maxThrowSpeed) vel = vel.normalized * maxThrowSpeed;
        g.transform.SetParent(null, true);
        Grenade.Throw(g, vel, Random.insideUnitSphere * 8f, fuseTime, explosion, player != null ? player.transform.root : null);
    }

    private void KeyboardThrow()
    {
        Camera cam = Camera.main;
        if (!Playing || Count <= 0 || cam == null) return;
        Count--;
        GameObject g = BuildGrenadeVisual(true);
        g.transform.position = cam.transform.position + cam.transform.forward * 0.4f;
        Vector3 v = (cam.transform.forward + Vector3.up * 0.35f).normalized * 11f;
        Grenade.Throw(g, v, Random.insideUnitSphere * 8f, fuseTime, explosion, player != null ? player.transform.root : null);
    }

    // Une grenade tenue au moment d'une fin de partie est simplement retirée (et rendue au stock).
    private void DropHeld(int hand)
    {
        if (held[hand] == null) return;
        Destroy(held[hand]);
        held[hand] = null;
        Count = Mathf.Min(maxCarried, Count + 1);
    }

    private Transform Hand(int i)
    {
        if (hands[i] == null)
        {
            GameObject h = GameObject.Find(i == 0 ? "Left Controller" : "Right Controller");
            if (h != null) hands[i] = h.transform;
        }
        return hands[i];
    }

    private Vector3 HandVelocity(int hand)
    {
        Queue<Vector3> p = history[hand];
        Queue<float> t = historyTime[hand];
        if (p.Count < 2) return Vector3.zero;
        Vector3[] pos = p.ToArray();
        float[] times = t.ToArray();
        float dt = times[times.Length - 1] - times[0];
        return dt > 0.001f ? (pos[pos.Length - 1] - pos[0]) / dt : Vector3.zero;
    }

    // ------------------------------------------------------------------ Mise à jour

    private void Update()
    {
        // Mémorise les positions des mains tenant une grenade (vitesse au lancer = ~0,1 s de mouvement).
        for (int i = 0; i < 2; i++)
        {
            if (held[i] == null) continue;
            history[i].Enqueue(held[i].transform.position);
            historyTime[i].Enqueue(Time.time);
            while (historyTime[i].Count > 2 && Time.time - historyTime[i].Peek() > 0.1f)
            {
                history[i].Dequeue();
                historyTime[i].Dequeue();
            }
        }

        if (player == null) return;
        float now = Time.time;
        if (Playing && SessionAllows() && pickups.Count < maxPickupsOnMap && now >= nextPickupSpawn)
        {
            nextPickupSpawn = now + pickupRespawnInterval;
            Vector3 pos;
            if (FindSpawnPoint(out pos)) pickups.Add(CreatePickup(pos));
        }

        Vector3 head = player.GetHeadPosition();
        for (int i = pickups.Count - 1; i >= 0; i--)
        {
            Pickup p = pickups[i];
            if (p.root == null) { pickups.RemoveAt(i); continue; }
            p.visual.localPosition = Vector3.up * (0.2f + Mathf.Sin((now - p.born) * 2.5f) * 0.04f);
            p.visual.localRotation = Quaternion.Euler(0f, (now - p.born) * 80f, 0f);

            if (!Playing || player.IsDead || Count >= maxCarried) continue;
            if (!Touching(p, head)) continue;
            Count++;
            GameSfx.Play(GameSfx.Reload, p.visual.position, 0.9f, 0f, 0f);
            Haptics.Pulse(global::Hand.Unknown, 0.3f, 0.05f);
            HitFeedback.Popup("+1 GRENADE", p.visual.position + Vector3.up * 0.3f, new Color(0.6f, 1f, 0.5f), 0.7f);
            Destroy(p.root.gameObject);
            pickups.RemoveAt(i);
        }
    }

    private bool Touching(Pickup p, Vector3 head)
    {
        Vector2 d = new Vector2(head.x - p.ground.x, head.z - p.ground.z);
        float above = head.y - p.ground.y;
        if (d.sqrMagnitude <= pickupRadius * pickupRadius && above > -0.2f && above < 2.4f) return true;
        for (int i = 0; i < 2; i++)
        {
            Transform h = Hand(i);
            if (h != null && (h.position - p.visual.position).sqrMagnitude <= handPickupRadius * handPickupRadius) return true;
        }
        return false;
    }

    private void ClearPickups()
    {
        foreach (Pickup p in pickups) if (p.root != null) Destroy(p.root.gameObject);
        pickups.Clear();
    }

    // ------------------------------------------------------------------ Grenades sur la carte

    private void BuildNavSampler()
    {
        NavMeshTriangulation tri = NavMesh.CalculateTriangulation();
        navV = tri.vertices;
        navI = tri.indices;
        int n = navI != null ? navI.Length / 3 : 0;
        navA = new float[n];
        navTotal = 0f;
        for (int i = 0; i < n; i++)
        {
            Vector3 a = navV[navI[i * 3]], b = navV[navI[i * 3 + 1]], c = navV[navI[i * 3 + 2]];
            navTotal += Vector3.Cross(b - a, c - a).magnitude * 0.5f;
            navA[i] = navTotal;
        }
    }

    private bool FindSpawnPoint(out Vector3 pos)
    {
        Vector3 p0 = player.transform.position;
        for (int attempt = 0; attempt < 30; attempt++)
        {
            Vector3 c;
            if (navTotal > 0f)
            {
                int i = System.Array.BinarySearch(navA, Random.value * navTotal);
                if (i < 0) i = ~i;
                i = Mathf.Clamp(i, 0, navA.Length - 1);
                Vector3 a = navV[navI[i * 3]], b = navV[navI[i * 3 + 1]], cc = navV[navI[i * 3 + 2]];
                float u = Random.value, v = Random.value;
                if (u + v > 1f) { u = 1f - u; v = 1f - v; }
                c = a + (b - a) * u + (cc - a) * v;
            }
            else
            {
                Vector2 r = Random.insideUnitCircle.normalized * Random.Range(4f, 18f);
                c = p0 + new Vector3(r.x, 0f, r.y);
            }
            Vector3 flat = c - p0; flat.y = 0f;
            if (flat.magnitude < 3f || flat.magnitude > 25f) continue;
            bool near = false;
            foreach (Pickup k in pickups) if (k.root != null && (k.ground - c).sqrMagnitude < 9f) near = true;
            if (near) continue;
            pos = c;
            return true;
        }
        pos = Vector3.zero;
        return false;
    }

    private Pickup CreatePickup(Vector3 ground)
    {
        GameObject root = new GameObject("Grenade à ramasser");
        root.layer = 2;
        root.transform.SetParent(transform, false);
        root.transform.position = ground;
        GameObject g = BuildGrenadeVisual(false);
        g.transform.SetParent(root.transform, false);
        g.transform.localScale = Vector3.one * 1.6f; // plus visible au sol

        Light l = g.AddComponent<Light>();
        l.type = LightType.Point;
        l.color = new Color(1f, 0.75f, 0.2f);
        l.intensity = 1.2f;
        l.range = 2f;
        l.shadows = LightShadows.None;

        GameObject beam = new GameObject("Faisceau");
        beam.transform.SetParent(root.transform, false);
        LineRenderer lr = beam.AddComponent<LineRenderer>();
        lr.sharedMaterial = ProceduralFx.Material;
        lr.useWorldSpace = false;
        lr.positionCount = 2;
        lr.SetPosition(0, Vector3.zero);
        lr.SetPosition(1, Vector3.up * 1.6f);
        lr.startWidth = 0.08f;
        lr.endWidth = 0.02f;
        lr.startColor = new Color(1f, 0.75f, 0.2f, 0.5f);
        lr.endColor = new Color(1f, 0.75f, 0.2f, 0f);
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        return new Pickup { root = root.transform, visual = g.transform, ground = ground, born = Time.time };
    }

    // Grenade en formes simples : corps vert olive, tête, levier et anneau.
    public static GameObject BuildGrenadeVisual(bool armed)
    {
        if (bodyMat == null) { bodyMat = MakeMaterial(new Color(0.22f, 0.3f, 0.16f)); metalMat = MakeMaterial(new Color(0.55f, 0.55f, 0.58f)); }
        GameObject root = new GameObject(armed ? "Grenade (dégoupillée)" : "Grenade");
        root.layer = 2;
        Part(root.transform, PrimitiveType.Sphere, Vector3.zero, new Vector3(0.07f, 0.085f, 0.07f), bodyMat);
        Part(root.transform, PrimitiveType.Cylinder, new Vector3(0f, 0.05f, 0f), new Vector3(0.032f, 0.012f, 0.032f), metalMat);
        Part(root.transform, PrimitiveType.Cube, new Vector3(0.024f, 0.02f, 0f), new Vector3(0.008f, 0.07f, 0.014f), metalMat); // levier
        if (!armed)
            Part(root.transform, PrimitiveType.Cylinder, new Vector3(-0.022f, 0.058f, 0f), new Vector3(0.028f, 0.002f, 0.028f), metalMat); // anneau
        SphereCollider c = root.AddComponent<SphereCollider>();
        c.radius = 0.04f;
        c.isTrigger = true; // pas de physique tant qu'elle n'est pas lancée
        return root;
    }

    private static void Part(Transform parent, PrimitiveType type, Vector3 pos, Vector3 size, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(type);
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
