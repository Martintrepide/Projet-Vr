using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;
using UnityEngine.XR.Interaction.Toolkit.Samples.StarterAssets;

// Pastilles de téléportation au pied et en haut des escaliers des maisons.
// Le joueur marche sur la pastille du bas : il est envoyé à l'étage. La pastille de l'étage le fait redescendre.
// Les escaliers de la map sont trop bas de plafond pour être montés à pied.
// Les points sont en coordonnées monde ; leur hauteur est recalée sur le sol au lancement.
// Au lancement, le sol de chaque étage est aussi rendu téléportable (zone invisible générée
// en sondant le sol autour du point d'arrivée) : une fois en haut, on s'y déplace avec le rayon.
// À l'étage, le joystick gauche passe aussi en déplacement continu (marche) : la téléportation
// en intérieur est souvent bloquée par le plafond. Il revient à la normale au rez-de-chaussée.
public class StairTeleporter : MonoBehaviour
{
    [Serializable]
    public class Staircase
    {
        public string name = "Maison";
        [Tooltip("Pastille au pied de l'escalier (rez-de-chaussée).")]
        public Vector3 bottomPad;
        [Tooltip("Point d'arrivée à l'étage.")]
        public Vector3 upstairsArrival;
        [Tooltip("Pastille à l'étage, pour redescendre.")]
        public Vector3 topPad;
        [Tooltip("Point d'arrivée au rez-de-chaussée (hors de la pastille du bas).")]
        public Vector3 downstairsArrival;
    }

    [SerializeField] Staircase[] staircases = new Staircase[0];
    [SerializeField] float padRadius = 0.4f;
    [SerializeField] float cooldown = 1f;
    [SerializeField] Color upColor = new Color(0.2f, 0.85f, 1f, 1f);
    [SerializeField] Color downColor = new Color(1f, 0.75f, 0.2f, 1f);
    [SerializeField] string upLabel = "Monter à l'étage";
    [SerializeField] string downLabel = "Descendre";

    [Header("Sol des étages (téléportation)")]
    [SerializeField] bool makeUpperFloorsTeleportable = true;
    [Tooltip("Distance maximale (m) autour du point d'arrivée explorée pour trouver le sol de l'étage.")]
    [SerializeField] float floorScanRadius = 11f;
    [Tooltip("Taille des cases de la zone générée (m). Plus petit = plus précis, plus lourd.")]
    [SerializeField] float floorCellSize = 0.3f;
    [Tooltip("Écart de hauteur toléré entre deux cases voisines (marches, seuils).")]
    [SerializeField] float floorStepTolerance = 0.25f;
    [Tooltip("Hauteur libre minimale au-dessus du sol pour qu'une case soit retenue (m).")]
    [SerializeField] float floorHeadroom = 1.3f;

    [Header("Déplacement à l'étage (joystick)")]
    [Tooltip("À l'étage, le joystick gauche fait marcher le joueur (déplacement continu).")]
    [SerializeField] bool smoothMoveUpstairs = true;
    [Tooltip("Active le déplacement continu partout, pas seulement à l'étage.")]
    [SerializeField] bool smoothMoveEverywhere = false;
    [Tooltip("Hauteur des pieds (m) au-dessus de laquelle le joueur est considéré à l'étage.")]
    [SerializeField] float upstairsHeight = 1.2f;

    class Pad
    {
        public Vector3 position;     // centre au niveau du sol
        public Vector3 destination;  // point d'arrivée au niveau du sol
        public bool wasInside = true;
        public Transform pulse;
        public Transform label;
    }

    Pad[] pads = new Pad[0];
    Transform rig;
    Transform head;
    float nextAllowed;
    ControllerInputActionManager[] inputManagers = new ControllerInputActionManager[0];
    bool[] originalSmoothMotion = new bool[0];
    int smoothState = -1; // -1 inconnu, 0 réglage d'origine, 1 marche activée

    private void Start()
    {
        Player player = FindAnyObjectByType<Player>();
        rig = player != null ? player.transform : null;
        if (Camera.main != null)
        {
            head = Camera.main.transform;
            if (rig == null) rig = head.root;
        }

        // Les escaliers laissés vides (tous les points à zéro) sont ignorés.
        List<Staircase> valid = new List<Staircase>();
        foreach (Staircase s in staircases)
        {
            if (s == null) continue;
            if (s.bottomPad == Vector3.zero && s.upstairsArrival == Vector3.zero && s.topPad == Vector3.zero) continue;
            valid.Add(s);
        }

        pads = new Pad[valid.Count * 2];
        for (int i = 0; i < valid.Count; i++)
        {
            Staircase s = valid[i];
            pads[i * 2] = CreatePad(s.name + " - monter", s.bottomPad, s.upstairsArrival, upColor, upLabel);
            pads[i * 2 + 1] = CreatePad(s.name + " - descendre", s.topPad, s.downstairsArrival, downColor, downLabel);
            if (makeUpperFloorsTeleportable)
                BuildUpperFloorArea(s.name, pads[i * 2].destination);
        }
    }

    // ------------------------------------------------------------------ Marche à l'étage

    void UpdateSmoothMotion()
    {
        if (!smoothMoveUpstairs && !smoothMoveEverywhere) return;
        if (inputManagers.Length == 0)
        {
            inputManagers = rig.GetComponentsInChildren<ControllerInputActionManager>(true);
            if (inputManagers.Length == 0) inputManagers = FindObjectsByType<ControllerInputActionManager>(FindObjectsSortMode.None);
            originalSmoothMotion = new bool[inputManagers.Length];
            for (int i = 0; i < inputManagers.Length; i++) originalSmoothMotion[i] = inputManagers[i].smoothMotionEnabled;
            if (inputManagers.Length == 0) { smoothMoveUpstairs = false; smoothMoveEverywhere = false; return; }
        }

        bool upstairs = rig.position.y > upstairsHeight;
        int wanted = (smoothMoveEverywhere || upstairs) ? 1 : 0;
        if (wanted == smoothState) return;
        smoothState = wanted;

        for (int i = 0; i < inputManagers.Length; i++)
        {
            if (inputManagers[i] == null) continue;
            bool isLeft = inputManagers[i].name.ToLowerInvariant().Contains("left");
            // Main gauche : marche à l'étage. Main droite : garde la téléportation.
            bool value = wanted == 1 ? (isLeft || originalSmoothMotion[i]) : originalSmoothMotion[i];
            if (inputManagers[i].smoothMotionEnabled != value) inputManagers[i].smoothMotionEnabled = value;
        }
    }

    // ------------------------------------------------------------------ Sol de l'étage

    // Sonde le sol autour du point d'arrivée (cases reliées entre elles, à la même hauteur)
    // et crée dessus une zone de téléportation invisible.
    void BuildUpperFloorArea(string houseName, Vector3 arrival)
    {
        float cell = Mathf.Max(0.1f, floorCellSize);
        int half = Mathf.CeilToInt(floorScanRadius / cell);
        int size = half * 2 + 1;
        float[] heights = new float[size * size];
        byte[] state = new byte[size * size]; // 0 = non testé, 1 = sol, 2 = rejeté

        Queue<int> queue = new Queue<int>();
        int start = half * size + half;
        float h0;
        if (!ProbeFloor(arrival.x, arrival.z, arrival.y, out h0))
        {
            Debug.LogWarning("StairTeleporter : sol de l'étage introuvable sous " + arrival + " (" + houseName + ").", this);
            return;
        }
        heights[start] = h0;
        state[start] = 1;
        queue.Enqueue(start);
        int count = 0;

        while (queue.Count > 0)
        {
            int idx = queue.Dequeue();
            count++;
            int ix = idx % size, iz = idx / size;
            for (int n = 0; n < 4; n++)
            {
                int nx = ix + (n == 0 ? 1 : n == 1 ? -1 : 0);
                int nz = iz + (n == 2 ? 1 : n == 3 ? -1 : 0);
                if (nx < 0 || nz < 0 || nx >= size || nz >= size) continue;
                int nIdx = nz * size + nx;
                if (state[nIdx] != 0) continue;
                float x = arrival.x + (nx - half) * cell;
                float z = arrival.z + (nz - half) * cell;
                float h;
                if (ProbeFloor(x, z, heights[idx], out h) && Mathf.Abs(h - heights[idx]) <= floorStepTolerance
                    && Mathf.Abs(h - h0) <= 0.6f)
                {
                    heights[nIdx] = h;
                    state[nIdx] = 1;
                    queue.Enqueue(nIdx);
                }
                else
                {
                    state[nIdx] = 2;
                }
            }
        }

        // Une case par carré, légèrement au-dessus du sol pour que le rayon la touche en premier.
        List<Vector3> verts = new List<Vector3>(count * 4);
        List<int> tris = new List<int>(count * 6);
        float e = cell * 0.5f + 0.01f;
        for (int idx = 0; idx < state.Length; idx++)
        {
            if (state[idx] != 1) continue;
            float x = (idx % size - half) * cell;
            float z = (idx / size - half) * cell;
            float y = heights[idx] - arrival.y + 0.03f;
            int b = verts.Count;
            verts.Add(new Vector3(x - e, y, z - e));
            verts.Add(new Vector3(x - e, y, z + e));
            verts.Add(new Vector3(x + e, y, z + e));
            verts.Add(new Vector3(x + e, y, z - e));
            tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
            tris.Add(b); tris.Add(b + 2); tris.Add(b + 3);
        }

        Mesh mesh = new Mesh();
        mesh.name = "Sol étage " + houseName;
        if (verts.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        mesh.RecalculateNormals();

        GameObject go = new GameObject("Sol étage (téléportation) - " + houseName);
        go.transform.SetParent(transform, true);
        go.transform.SetPositionAndRotation(arrival, Quaternion.identity);
        go.transform.localScale = Vector3.one;
        if (go.transform.lossyScale != Vector3.one)
        {
            go.transform.SetParent(null, true);
            go.transform.SetPositionAndRotation(arrival, Quaternion.identity);
        }
        MeshCollider mc = go.AddComponent<MeshCollider>();
        mc.sharedMesh = mesh;

        TeleportationArea area = go.AddComponent<TeleportationArea>();
        TeleportationArea reference = FindReferenceArea(area);
        area.interactionLayers = reference != null ? reference.interactionLayers : InteractionLayerMask.GetMask("Teleport");
        if (reference != null) area.teleportTrigger = reference.teleportTrigger;

        Debug.Log("StairTeleporter : sol de l'étage « " + houseName + " » rendu téléportable (" + count + " cases).", go);
    }

    TeleportationArea FindReferenceArea(TeleportationArea exclude)
    {
        foreach (TeleportationArea a in FindObjectsByType<TeleportationArea>(FindObjectsSortMode.None))
            if (a != exclude && a.transform.parent != transform) return a;
        return null;
    }

    // Premier sol rencontré en descendant depuis (hauteur de référence + hauteur libre).
    bool ProbeFloor(float x, float z, float refY, out float floorY)
    {
        floorY = refY;
        Vector3 from = new Vector3(x, refY + floorHeadroom, z);
        float maxDist = floorHeadroom + 0.6f;
        RaycastHit[] hits = Physics.RaycastAll(from, Vector3.down, maxDist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        RaycastHit bestHit = default(RaycastHit);
        foreach (RaycastHit hit in hits)
        {
            Collider c = hit.collider;
            if (rig != null && c.transform.IsChildOf(rig)) continue;
            if (c.GetComponentInParent<Weapon>() != null) continue;
            if (c.GetComponentInParent<EnemyAI1>() != null) continue;
            if (c.GetComponentInParent<Rigidbody>() != null && !c.GetComponentInParent<Rigidbody>().isKinematic) continue;
            if (c.GetComponent<TeleportationArea>() != null) continue;
            if (hit.distance < best) { best = hit.distance; bestHit = hit; }
        }
        if (best == float.MaxValue) return false;
        if (bestHit.normal.y < 0.8f) return false;           // mur ou pente
        if (Mathf.Abs(bestHit.point.y - refY) > 0.5f) return false; // autre niveau (sol du bas, meuble...)
        floorY = bestHit.point.y;
        return true;
    }

    private void Update()
    {
        if (head == null || rig == null) return;
        UpdateSmoothMotion();
        Vector3 h = head.position;

        float t = Time.time;
        foreach (Pad pad in pads)
        {
            if (pad.pulse != null)
            {
                float k = Mathf.Repeat(t * 0.8f, 1f);
                pad.pulse.localScale = Vector3.one * Mathf.Lerp(0.3f, 1f, k);
            }
            if (pad.label != null)
            {
                Vector3 look = pad.label.position - h;
                look.y = 0f;
                if (look.sqrMagnitude > 1e-4f) pad.label.rotation = Quaternion.LookRotation(look);
            }
        }

        for (int i = 0; i < pads.Length; i++)
        {
            Pad pad = pads[i];
            Vector2 d = new Vector2(h.x - pad.position.x, h.z - pad.position.z);
            float above = h.y - pad.position.y;
            bool inside = d.sqrMagnitude <= padRadius * padRadius && above > 0.3f && above < 2.6f;

            if (inside && !pad.wasInside && t >= nextAllowed)
            {
                Teleport(pad.destination);
                nextAllowed = t + cooldown;
                foreach (Pad p in pads) p.wasInside = true; // il faut ressortir d'une pastille avant qu'elle reserve
                return;
            }
            pad.wasInside = inside;
        }
    }

    void Teleport(Vector3 destination)
    {
        // Déplace le rig pour que la tête arrive à la verticale du point, pieds au niveau du sol.
        Vector3 h = head.position;
        Vector3 offset = new Vector3(destination.x - h.x, destination.y - rig.position.y, destination.z - h.z);

        CharacterController cc = rig.GetComponent<CharacterController>();
        bool ccWasEnabled = cc != null && cc.enabled;
        if (ccWasEnabled) cc.enabled = false;
        rig.position += offset;
        Physics.SyncTransforms();
        if (ccWasEnabled) cc.enabled = true;

        GameSfx.Play(GameSfx.Click, destination + Vector3.up * 1.2f, 0.7f, 0f, 0f);
    }

    // Hauteur du sol sous un point (le sol de la map, ou le plan de téléportation s'il est au-dessus).
    Vector3 SnapToFloor(Vector3 p)
    {
        RaycastHit[] hits = Physics.RaycastAll(p + Vector3.up * 1f, Vector3.down, 2.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float best = float.NegativeInfinity;
        foreach (RaycastHit hit in hits)
        {
            if (rig != null && hit.collider.transform.IsChildOf(rig)) continue;
            if (hit.collider.GetComponentInParent<Weapon>() != null) continue;
            if (hit.collider.GetComponentInParent<EnemyAI1>() != null) continue;
            if (hit.point.y > best) best = hit.point.y;
        }
        if (!float.IsNegativeInfinity(best)) p.y = best;
        return p;
    }

    Pad CreatePad(string padName, Vector3 position, Vector3 destination, Color color, string text)
    {
        Pad pad = new Pad
        {
            position = SnapToFloor(position),
            destination = SnapToFloor(destination),
        };

        GameObject root = new GameObject(padName);
        root.layer = 2; // Ignore Raycast
        root.transform.SetParent(transform, false);
        root.transform.position = pad.position + Vector3.up * 0.02f;

        Ring(root.transform, "Cercle", padRadius, 0.04f, color);
        pad.pulse = Ring(root.transform, "Onde", padRadius, 0.02f, new Color(color.r, color.g, color.b, 0.6f)).transform;
        Beam(root.transform, color);

        Canvas canvas = UiFactory.WorldCanvas("Texte", root.transform, new Vector2(0.7f, 0.14f));
        canvas.transform.localPosition = Vector3.up * 1.55f;
        TextMeshProUGUI label = UiFactory.Text(canvas.transform, "Label", 70f, TextAlignmentOptions.Center);
        label.text = text;
        label.color = color;
        label.fontStyle = FontStyles.Bold;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        pad.label = canvas.transform;
        return pad;
    }

    static LineRenderer Ring(Transform parent, string name, float radius, float width, Color color)
    {
        GameObject go = new GameObject(name);
        go.layer = 2;
        go.transform.SetParent(parent, false);
        LineRenderer lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = ProceduralFx.Material;
        lr.useWorldSpace = false;
        lr.loop = true;
        lr.widthMultiplier = width;
        lr.startColor = lr.endColor = color;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        const int segments = 48;
        lr.positionCount = segments;
        for (int i = 0; i < segments; i++)
        {
            float a = i * Mathf.PI * 2f / segments;
            lr.SetPosition(i, new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
        }
        return lr;
    }

    static void Beam(Transform parent, Color color)
    {
        GameObject go = new GameObject("Faisceau");
        go.layer = 2;
        go.transform.SetParent(parent, false);
        LineRenderer lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = ProceduralFx.Material;
        lr.useWorldSpace = false;
        lr.positionCount = 2;
        lr.SetPosition(0, Vector3.zero);
        lr.SetPosition(1, Vector3.up * 1.3f);
        lr.startWidth = 0.12f;
        lr.endWidth = 0.02f;
        lr.startColor = new Color(color.r, color.g, color.b, 0.45f);
        lr.endColor = new Color(color.r, color.g, color.b, 0f);
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
    }

    private void OnDrawGizmos()
    {
        if (staircases == null) return;
        foreach (Staircase s in staircases)
        {
            Gizmos.color = upColor;
            Gizmos.DrawWireSphere(s.bottomPad, padRadius);
            Gizmos.DrawLine(s.bottomPad, s.upstairsArrival);
            Gizmos.DrawSphere(s.upstairsArrival, 0.1f);
            Gizmos.color = downColor;
            Gizmos.DrawWireSphere(s.topPad, padRadius);
            Gizmos.DrawLine(s.topPad, s.downstairsArrival);
            Gizmos.DrawSphere(s.downstairsArrival, 0.1f);
        }
    }
}
