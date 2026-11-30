using System.Collections;
using UnityEngine;

// Casque et gilet pare-balles des ennemis (tirés au hasard à l'apparition).
// - Le casque absorbe une partie des dégâts des tirs à la tête ; le gilet, une partie des tirs au corps.
// - Chaque protection a une résistance : une fois épuisée, elle saute et ne protège plus.
// Les pièces sont construites en formes simples et suivent les os de la tête et du buste.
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

    [Header("Difficulté")]
    [Tooltip("Chance supplémentaire de casque / gilet par vague (ajoutée par le spawner).")]
    [SerializeField] private float chanceBonusPerWave = 0.05f;

    public bool HasHelmet => helmetHP > 0f;
    public bool HasVest => vestHP > 0f;

    private float helmetHP, vestHP;
    private Transform helmet, vest;
    private Material helmetMat, vestMat, pouchMat;
    private bool built;

    // Appelé par EnemyAI1 avec les os du personnage (pose de référence).
    public void Init(Transform head, Transform chest, Transform hips, Transform leftArm, Transform rightArm, float waveBonus)
    {
        if (built) return;
        built = true;
        float bonus = waveBonus * chanceBonusPerWave;

        if (head != null && Random.value < Mathf.Clamp01(helmetChance + bonus))
        {
            helmetHP = helmetDurability;
            helmet = BuildHelmet(head);
        }
        if (chest != null && Random.value < Mathf.Clamp01(vestChance + bonus))
        {
            vestHP = vestDurability;
            vest = BuildVest(chest, hips, leftArm, rightArm);
        }
    }

    // Réduit les dégâts selon la zone touchée. Renvoie les dégâts restants.
    public float Absorb(float damage, bool headshot, Vector3 contactPoint)
    {
        if (headshot && helmetHP > 0f)
            return Absorb(damage, helmetReduction, ref helmetHP, ref helmet, contactPoint);
        if (!headshot && vestHP > 0f)
            return Absorb(damage, vestReduction, ref vestHP, ref vest, contactPoint);
        return damage;
    }

    private float Absorb(float damage, float reduction, ref float hp, ref Transform piece, Vector3 contactPoint)
    {
        float absorbed = Mathf.Min(hp, damage * reduction);
        hp -= absorbed;
        // Étincelles et bruit métallique au lieu du sang.
        ProceduralFx.Impact(contactPoint, (contactPoint - transform.position - Vector3.up).normalized);
        GameSfx.Play(GameSfx.Click, contactPoint, 0.9f, 0.3f);
        if (hp <= 0f && piece != null)
        {
            StartCoroutine(PopOff(piece));
            piece = null;
        }
        return damage - absorbed;
    }

    private IEnumerator PopOff(Transform piece)
    {
        piece.SetParent(null, true);
        Destroy(piece.gameObject, 1.2f); // au cas où l'ennemi disparaît avant la fin
        Vector3 vel = (Vector3.up * 2.5f + Random.insideUnitSphere * 1.5f);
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

    private Transform BuildHelmet(Transform head)
    {
        Vector3 up = transform.up, fwd = transform.forward;
        // Hauteur de la tête : de l'os de la tête au sommet du collider.
        float top = head.position.y + 0.24f;
        CapsuleCollider cap = GetComponent<CapsuleCollider>();
        if (cap != null) top = Mathf.Max(head.position.y + 0.12f, transform.TransformPoint(cap.center + Vector3.up * cap.height * 0.5f).y);
        float headH = Mathf.Clamp(top - head.position.y, 0.12f, 0.45f);
        float r = headH * 0.62f;

        GameObject root = new GameObject("Casque");
        root.transform.SetPositionAndRotation(head.position + up * (headH * 0.62f) - fwd * (headH * 0.04f), transform.rotation);
        helmetMat = MakeMaterial(helmetColor);

        // Coque (demi-sphère aplatie) + visière + bord.
        Part(root.transform, PrimitiveType.Sphere, new Vector3(0f, 0f, 0f), new Vector3(r * 2.15f, r * 1.55f, r * 2.3f), helmetMat);
        Part(root.transform, PrimitiveType.Cube, new Vector3(0f, -r * 0.22f, r * 1.05f), new Vector3(r * 1.7f, r * 0.12f, r * 0.45f), helmetMat);
        Part(root.transform, PrimitiveType.Cylinder, new Vector3(0f, -r * 0.3f, 0f), new Vector3(r * 2.25f, r * 0.04f, r * 2.35f), helmetMat);
        root.transform.SetParent(head, true);
        return root.transform;
    }

    private Transform BuildVest(Transform chest, Transform hips, Transform leftArm, Transform rightArm)
    {
        Vector3 fwd = transform.forward;
        float width = (leftArm != null && rightArm != null) ? Vector3.Distance(leftArm.position, rightArm.position) * 0.92f : 0.38f;
        float shoulderY = (leftArm != null && rightArm != null) ? (leftArm.position.y + rightArm.position.y) * 0.5f : chest.position.y + 0.15f;
        float bottomY = hips != null ? hips.position.y + 0.06f : shoulderY - 0.5f;
        float height = Mathf.Clamp(shoulderY - bottomY, 0.25f, 0.8f);
        float depth = Mathf.Clamp(width * 0.62f, 0.18f, 0.32f);

        Vector3 center = new Vector3(chest.position.x, (shoulderY + bottomY) * 0.5f, chest.position.z) + fwd * (depth * 0.08f);
        GameObject root = new GameObject("Gilet pare-balles");
        root.transform.SetPositionAndRotation(center, transform.rotation);
        vestMat = MakeMaterial(vestColor);
        pouchMat = MakeMaterial(vestColor * 0.75f + new Color(0f, 0f, 0f, 1f));

        Part(root.transform, PrimitiveType.Cube, Vector3.zero, new Vector3(width, height, depth), vestMat);
        // Plaque avant et poches.
        Part(root.transform, PrimitiveType.Cube, new Vector3(0f, height * 0.12f, depth * 0.52f), new Vector3(width * 0.7f, height * 0.55f, 0.03f), pouchMat);
        for (int i = -1; i <= 1; i++)
            Part(root.transform, PrimitiveType.Cube, new Vector3(i * width * 0.26f, -height * 0.3f, depth * 0.55f), new Vector3(width * 0.2f, height * 0.22f, 0.06f), pouchMat);
        root.transform.SetParent(chest, true);
        return root.transform;
    }

    private static void Part(Transform parent, PrimitiveType type, Vector3 localPos, Vector3 size, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.layer = 2; // Ignore Raycast
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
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

    private void OnDestroy()
    {
        if (helmetMat != null) Destroy(helmetMat);
        if (vestMat != null) Destroy(vestMat);
        if (pouchMat != null) Destroy(pouchMat);
    }
}
