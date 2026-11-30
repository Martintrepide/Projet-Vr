using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Casque et gilet pare-balles des ennemis (tirés au hasard à l'apparition).
// - Le casque absorbe une partie des dégâts des tirs à la tête ; le gilet, une partie des tirs au corps.
// - Chaque protection a une résistance : une fois épuisée, elle saute et ne protège plus.
// Les pièces sont construites en formes simples, dimensionnées sur le personnage Synty
// (mesures prises sur le modèle, mises à l'échelle selon la hauteur du bassin), et suivent les os :
// haut du gilet sur la poitrine, bas du gilet sur le ventre, épaulières sur les bras, casque sur la tête.
[DisallowMultipleComponent]
public class EnemyArmor : MonoBehaviour
{
    [Header("Casque")]
    [Range(0f, 1f)] [SerializeField] private float helmetChance = 0.4f;
    [Tooltip("Part des dégâts à la tête absorbée par le casque (0,5 = moitié).")]
    [Range(0f, 1f)] [SerializeField] private float helmetReduction = 0.6f;
    [Tooltip("Dégâts que le casque peut absorber avant de sauter.")]
    [SerializeField] private float helmetDurability = 40f;
    [SerializeField] private Color helmetColor = new Color(0.25f, 0.3f, 0.2f);

    [Header("Gilet pare-balles")]
    [Range(0f, 1f)] [SerializeField] private float vestChance = 0.35f;
    [Range(0f, 1f)] [SerializeField] private float vestReduction = 0.4f;
    [SerializeField] private float vestDurability = 60f;
    [SerializeField] private Color vestColor = new Color(0.18f, 0.2f, 0.17f);
    [Tooltip("Agrandit ou réduit toutes les pièces du gilet (1 = taille mesurée sur le personnage).")]
    [SerializeField] private float vestSizeFactor = 1f;

    [Header("Difficulté")]
    [Tooltip("Chance supplémentaire de casque / gilet par vague.")]
    [SerializeField] private float chanceBonusPerWave = 0.05f;

    public bool HasHelmet => helmetHP > 0f;
    public bool HasVest => vestHP > 0f;

    // Mesures du personnage de référence (hauteur du bassin 0,876 m), en mètres, repère du personnage
    // (x vers la droite, y vers le haut, z vers l'avant).
    const float RefHips = 0.876f;

    private float helmetHP, vestHP;
    private readonly List<Transform> helmetParts = new List<Transform>();
    private readonly List<Transform> vestParts = new List<Transform>();
    private readonly List<Material> materials = new List<Material>();
    private bool built;
    private float k = 1f; // échelle du personnage

    public void Init(EnemyAnimation anim, float waveBonus)
    {
        if (built || anim == null) return;
        built = true;
        float bonus = waveBonus * chanceBonusPerWave;

        if (anim.HipsBone != null)
            k = Mathf.Clamp(transform.InverseTransformPoint(anim.HipsBone.position).y / RefHips, 0.5f, 2f);

        if (anim.HeadBone != null && Random.value < Mathf.Clamp01(helmetChance + bonus))
        {
            helmetHP = helmetDurability;
            BuildHelmet(anim.HeadBone);
        }
        if (anim.ChestBone != null && Random.value < Mathf.Clamp01(vestChance + bonus))
        {
            vestHP = vestDurability;
            BuildVest(anim);
        }
    }

    // Chances imposées par la mission (valeur négative = garder le réglage du prefab). Avant Init.
    public void SetChances(float helmet, float vest)
    {
        if (helmet >= 0f) helmetChance = Mathf.Clamp01(helmet);
        if (vest >= 0f) vestChance = Mathf.Clamp01(vest);
        if (helmet >= 0f || vest >= 0f) chanceBonusPerWave = 0f;
    }

    // Chef : casque rouge et gilet, trois fois plus résistants. Avant Init.
    public void MakeBoss()
    {
        helmetChance = 1f;
        vestChance = 1f;
        helmetDurability *= 3f;
        vestDurability *= 3f;
        helmetColor = new Color(0.75f, 0.08f, 0.08f);
    }

    // Réduit les dégâts selon la zone touchée. Renvoie les dégâts restants.
    public float Absorb(float damage, bool headshot, Vector3 contactPoint, Weapon weapon)
    {
        if (headshot && helmetHP > 0f)
            return Absorb(damage, helmetReduction, ref helmetHP, helmetParts, contactPoint, weapon, true);
        if (!headshot && vestHP > 0f)
            return Absorb(damage, vestReduction, ref vestHP, vestParts, contactPoint, weapon, false);
        return damage;
    }

    private float Absorb(float damage, float reduction, ref float hp, List<Transform> parts, Vector3 contactPoint, Weapon weapon, bool helmet)
    {
        float absorbed = Mathf.Min(hp, damage * reduction);
        hp -= absorbed;
        bool broke = hp <= 0f;
        // Étincelles au lieu du sang, son métallique et vibration.
        ProceduralFx.Impact(contactPoint, (contactPoint - transform.position - Vector3.up).normalized);
        ProceduralFx.Impact(contactPoint, Vector3.up);
        HitFeedback.ArmorHit(contactPoint, weapon, helmet, broke);
        if (broke)
        {
            foreach (Transform p in parts) if (p != null) StartCoroutine(PopOff(p));
            parts.Clear();
        }
        return damage - absorbed;
    }

    private IEnumerator PopOff(Transform piece)
    {
        piece.SetParent(null, true);
        Destroy(piece.gameObject, 1.2f); // au cas où l'ennemi disparaît avant la fin
        Vector3 vel = Vector3.up * 2.5f + Random.insideUnitSphere * 1.5f;
        Vector3 spin = Random.insideUnitSphere * 540f;
        Vector3 startScale = piece.localScale;
        float t = 0f;
        while (t < 0.8f && piece != null)
        {
            t += Time.deltaTime;
            vel += Physics.gravity * Time.deltaTime;
            piece.position += vel * Time.deltaTime;
            piece.Rotate(spin * Time.deltaTime, Space.World);
            if (t > 0.5f) piece.localScale = startScale * Mathf.Lerp(1f, 0f, (t - 0.5f) / 0.3f);
            yield return null;
        }
        if (piece != null) Destroy(piece.gameObject);
    }

    // ------------------------------------------------------------------ Construction

    // Point du repère du personnage (mesures de référence) vers le monde.
    private Vector3 P(float x, float y, float z)
    {
        return transform.TransformPoint(new Vector3(x, y, z) * k);
    }

    private Transform Group(string name, Vector3 refCenter, Transform bone, List<Transform> list)
    {
        GameObject g = new GameObject(name);
        g.transform.SetPositionAndRotation(P(refCenter.x, refCenter.y, refCenter.z), transform.rotation);
        g.transform.SetParent(bone, true);
        list.Add(g.transform);
        return g.transform;
    }

    // Casque : calotte au-dessus des yeux, visière et couvre-nuque. Le visage reste visible.
    private void BuildHelmet(Transform head)
    {
        Material shell = MakeMaterial(helmetColor);
        Material strap = MakeMaterial(helmetColor * 0.55f + new Color(0f, 0f, 0f, 1f));
        Transform g = Group("Casque", new Vector3(0f, 1.70f, 0.005f), head, helmetParts);
        float s = k;
        Part(g, PrimitiveType.Sphere, new Vector3(0f, 0.005f, 0f) * s, new Vector3(0.33f, 0.24f, 0.33f) * s, shell);           // calotte
        Part(g, PrimitiveType.Cylinder, new Vector3(0f, -0.06f, 0f) * s, new Vector3(0.335f, 0.025f, 0.335f) * s, shell);       // bord
        Part(g, PrimitiveType.Cube, new Vector3(0f, -0.075f, 0.155f) * s, new Vector3(0.24f, 0.022f, 0.07f) * s, shell);     // visière
        Part(g, PrimitiveType.Cube, new Vector3(0f, -0.08f, -0.15f) * s, new Vector3(0.26f, 0.08f, 0.05f) * s, shell);      // couvre-nuque
        Part(g, PrimitiveType.Cube, new Vector3(0f, 0.03f, 0.165f) * s, new Vector3(0.07f, 0.04f, 0.02f) * s, strap);       // support lunettes
        for (int side = -1; side <= 1; side += 2)
            Part(g, PrimitiveType.Cube, new Vector3(side * 0.158f, -0.13f, 0.01f) * s, new Vector3(0.015f, 0.13f, 0.025f) * s, strap); // jugulaires
    }

    // Gilet : couvre tout le torse, de la ceinture aux épaules (mesuré : largeur 0,38 m, profondeur 0,30 m,
    // de 0,85 m à 1,40 m de haut sur le personnage de référence).
    private void BuildVest(EnemyAnimation anim)
    {
        Material body = MakeMaterial(vestColor);
        Material plate = MakeMaterial(vestColor * 1.25f + new Color(0f, 0f, 0f, 1f));
        Material dark = MakeMaterial(vestColor * 0.6f + new Color(0f, 0f, 0f, 1f));
        float s = k * Mathf.Max(0.5f, vestSizeFactor);
        float zc = -0.008f; // centre du torse en profondeur

        Transform chest = anim.ChestBone;
        Transform belly = anim.SpineBone != null ? anim.SpineBone : chest;

        // Bas du gilet (ventre) : suit le bas du dos.
        Transform low = Group("Gilet bas", new Vector3(0f, 0.985f, zc), belly, vestParts);
        Part(low, PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.47f, 0.13f, 0.37f) * s, body);                  // 0,26 m de haut
        Part(low, PrimitiveType.Cylinder, new Vector3(0f, -0.12f, 0f) * s, new Vector3(0.49f, 0.03f, 0.39f) * s, dark); // ceinture
        for (int i = -1; i <= 1; i++)                                                                                    // poches
            Part(low, PrimitiveType.Cube, new Vector3(i * 0.105f, -0.02f, 0.19f) * s, new Vector3(0.085f, 0.11f, 0.06f) * s, dark);
        for (int side = -1; side <= 1; side += 2)                                                                       // poches latérales
            Part(low, PrimitiveType.Cube, new Vector3(side * 0.235f, -0.03f, 0f) * s, new Vector3(0.05f, 0.1f, 0.12f) * s, dark);

        // Haut du gilet (poitrine) : suit la poitrine.
        Transform up = Group("Gilet haut", new Vector3(0f, 1.22f, zc), chest, vestParts);
        Part(up, PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.5f, 0.12f, 0.38f) * s, body);                     // 0,24 m de haut
        Part(up, PrimitiveType.Cube, new Vector3(0f, 0.02f, 0.19f) * s, new Vector3(0.34f, 0.3f, 0.045f) * s, plate);  // plaque avant
        Part(up, PrimitiveType.Cube, new Vector3(0f, 0.02f, -0.19f) * s, new Vector3(0.36f, 0.32f, 0.045f) * s, plate); // plaque dos
        Part(up, PrimitiveType.Cube, new Vector3(0f, 0.07f, 0.218f) * s, new Vector3(0.2f, 0.07f, 0.02f) * s, dark);    // bande velcro
        // Bretelles et col.
        for (int side = -1; side <= 1; side += 2)
            Part(up, PrimitiveType.Cube, new Vector3(side * 0.12f, 0.15f, 0f) * s, new Vector3(0.1f, 0.05f, 0.39f) * s, body);
        Part(up, PrimitiveType.Cube, new Vector3(0f, 0.17f, -0.16f) * s, new Vector3(0.24f, 0.07f, 0.06f) * s, dark);   // col arrière

        // Épaulières : sur le haut des bras (elles suivent les bras quand ils tiennent l'arme).
        if (anim.LeftUpperArmBone != null)
        {
            Transform l = Group("Épaulière G", new Vector3(-0.27f, 1.355f, -0.01f), anim.LeftUpperArmBone, vestParts);
            Part(l, PrimitiveType.Sphere, Vector3.zero, new Vector3(0.2f, 0.11f, 0.2f) * s, body);
        }
        if (anim.RightUpperArmBone != null)
        {
            Transform r = Group("Épaulière D", new Vector3(0.27f, 1.355f, -0.01f), anim.RightUpperArmBone, vestParts);
            Part(r, PrimitiveType.Sphere, Vector3.zero, new Vector3(0.2f, 0.11f, 0.2f) * s, body);
        }
    }

    private static void Part(Transform parent, PrimitiveType type, Vector3 localPos, Vector3 size, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.layer = 2; // Ignore Raycast
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = Quaternion.identity;
        // Les parents sont attachés à des os mis à l'échelle : on compense pour garder la taille voulue.
        Vector3 ls = parent.lossyScale;
        go.transform.localScale = new Vector3(size.x / ls.x, size.y / ls.y, size.z / ls.z);
        Vector3 lp = localPos;
        go.transform.localPosition = new Vector3(lp.x / ls.x, lp.y / ls.y, lp.z / ls.z);
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
    }

    private Material MakeMaterial(Color c)
    {
        GameObject tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Material m = new Material(tmp.GetComponent<MeshRenderer>().sharedMaterial);
        Object.DestroyImmediate(tmp);
        c.a = 1f;
        m.color = c;
        materials.Add(m);
        return m;
    }

    private void OnDestroy()
    {
        foreach (Material m in materials) if (m != null) Destroy(m);
    }
}
