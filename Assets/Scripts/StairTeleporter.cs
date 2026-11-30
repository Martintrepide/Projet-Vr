using System;
using TMPro;
using UnityEngine;

// Pastilles de téléportation au pied et en haut des escaliers des maisons.
// Le joueur marche sur la pastille du bas : il est envoyé à l'étage. La pastille de l'étage le fait redescendre.
// Les escaliers de la map sont trop bas de plafond pour être montés à pied.
// Les points sont en coordonnées monde ; leur hauteur est recalée sur le sol au lancement.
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

    private void Start()
    {
        Player player = FindAnyObjectByType<Player>();
        rig = player != null ? player.transform : null;
        if (Camera.main != null)
        {
            head = Camera.main.transform;
            if (rig == null) rig = head.root;
        }

        pads = new Pad[staircases.Length * 2];
        for (int i = 0; i < staircases.Length; i++)
        {
            Staircase s = staircases[i];
            pads[i * 2] = CreatePad(s.name + " - monter", s.bottomPad, s.upstairsArrival, upColor, upLabel);
            pads[i * 2 + 1] = CreatePad(s.name + " - descendre", s.topPad, s.downstairsArrival, downColor, downLabel);
        }
    }

    private void Update()
    {
        if (head == null || rig == null) return;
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
