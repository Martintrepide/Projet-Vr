using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
#if UNITY_EDITOR
using UnityEditor;
#endif

// Ajoute au lancement un fusil de précision (SniperRifle) sur le râtelier, à côté des autres armes.
// L'arme est faite à partir du fusil déjà réglé dans la scène (même saisie, même rigidbody) :
// on remplace seulement son modèle (sniper du pack ithappy), son collider et son comportement.
// Le script se crée tout seul ; on peut aussi le poser à la main pour régler le modèle ou la position.
public class PlayerSniperSpawner : MonoBehaviour
{
    const string ModelPath = "Assets/ithappy/Weapons_FREE/Prefabs/sniper_rifle_001.prefab";

    [Tooltip("Modèle du sniper. Vide = celui de la liste d'armes des ennemis (Sniper).")]
    [SerializeField] private GameObject sniperModel;
    [Tooltip("Décalage sur le côté par rapport au fusil (m), pour le poser sur le râtelier.")]
    [SerializeField] private float sideOffsetFromRifle = 0.9f;
    // Points de prise en main (coordonnées normalisées, mêmes conventions que EnemyWeaponProfile).
    [SerializeField] private Vector2 rifleGrip = new Vector2(-0.42f, -0.5f);
    [SerializeField] private Vector2 sniperGrip = new Vector2(-0.46f, -0.35f);
    [SerializeField] private Vector2 sniperMuzzle = new Vector2(1f, 0.69f);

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
        if (FindAnyObjectByType<PlayerSniperSpawner>() != null) return;
        if (FindAnyObjectByType<SniperRifle>() != null) return;
        if (FindAnyObjectByType<Rifle>() == null) return;
        new GameObject("Player Sniper Spawner (auto)").AddComponent<PlayerSniperSpawner>();
    }

    private void Start()
    {
        if (FindAnyObjectByType<SniperRifle>() != null) return;
        Spawn();
    }

    private void Spawn()
    {
        Rifle template = FindAnyObjectByType<Rifle>();
        if (template == null)
        {
            Debug.LogWarning("PlayerSniperSpawner : aucun fusil (Rifle) dans la scène pour servir de base au sniper.", this);
            return;
        }
        GameObject model = FindModel();
        if (model == null)
        {
            Debug.LogWarning("PlayerSniperSpawner : modèle du sniper introuvable (" + ModelPath + ").", this);
            return;
        }

        // Copie inactive du fusil : rien ne démarre avant qu'on ait fini de la transformer.
        GameObject src = template.gameObject;
        bool wasActive = src.activeSelf;
        src.SetActive(false);
        Vector3 pos = src.transform.position + src.transform.right * sideOffsetFromRifle;
        GameObject clone = Instantiate(src, pos, src.transform.rotation);
        src.SetActive(wasActive);
        clone.name = "Sniper";

        Transform root = clone.transform;
        Bounds rifleB = MainBounds(root, root);

        // Ancien comportement, colliders et visuels du fusil retirés.
        DestroyImmediate(clone.GetComponent<Rifle>());
        XRGrabInteractable grab = clone.GetComponent<XRGrabInteractable>();
        foreach (Collider c in clone.GetComponentsInChildren<Collider>(true)) DestroyImmediate(c);
        foreach (MeshRenderer r in clone.GetComponentsInChildren<MeshRenderer>(true)) r.enabled = false;
        if (grab != null) grab.colliders.Clear();

        // Nouveau modèle, placé pour que la main tienne la poignée du sniper comme celle du fusil.
        GameObject visual = CopyVisuals(model);
        visual.name = "Modèle sniper";
        visual.transform.SetParent(root, false);
        Bounds sniperB = MainBounds(visual.transform, root);
        Vector3 offset = Point(rifleB, rifleGrip) - Point(sniperB, sniperGrip);
        visual.transform.localPosition = offset;

        // Collider de saisie sur l'ensemble du modèle.
        Bounds all = AllBounds(visual.transform, root);
        GameObject colGo = new GameObject("Collider");
        colGo.transform.SetParent(root, false);
        BoxCollider box = colGo.AddComponent<BoxCollider>();
        box.center = all.center;
        box.size = all.size;
        if (grab != null) grab.colliders.Add(box);

        // Bouche du canon.
        Transform spawn = root.Find("bullet spawn");
        if (spawn == null)
        {
            spawn = new GameObject("bullet spawn").transform;
            spawn.SetParent(root, false);
        }
        spawn.localPosition = Point(sniperB, sniperMuzzle) + offset;
        spawn.localRotation = Quaternion.identity;

        SniperRifle sniper = clone.AddComponent<SniperRifle>();
        sniper.Configure(spawn);
        clone.SetActive(true);
    }

    private GameObject FindModel()
    {
        if (sniperModel != null) return sniperModel;
        Enemy_Spawner spawner = FindAnyObjectByType<Enemy_Spawner>();
        if (spawner != null && spawner.EnemyPrefab != null)
        {
            EnemyAnimation anim = spawner.EnemyPrefab.GetComponent<EnemyAnimation>();
            if (anim != null)
            {
                GameObject p = anim.FindWeaponPrefab("Sniper");
                if (p != null) return p;
            }
        }
#if UNITY_EDITOR
        return AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
#else
        return null;
#endif
    }

    // Point normalisé (x le long du canon +Z, y en hauteur +Y) sur une boîte.
    private static Vector3 Point(Bounds b, Vector2 n)
    {
        return b.center + new Vector3(0f, n.y * b.extents.y, n.x * b.extents.z);
    }

    // Boîte de la plus grosse pièce, exprimée dans le repère de 'space'.
    private static Bounds MainBounds(Transform root, Transform space)
    {
        Bounds best = new Bounds(Vector3.zero, Vector3.zero);
        float bestVol = -1f;
        foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            Bounds b = ToSpace(mf, space);
            float vol = b.size.x * b.size.y * b.size.z;
            if (vol > bestVol) { bestVol = vol; best = b; }
        }
        return best;
    }

    private static Bounds AllBounds(Transform root, Transform space)
    {
        bool first = true;
        Bounds all = new Bounds(Vector3.zero, Vector3.zero);
        foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            Bounds b = ToSpace(mf, space);
            if (first) { all = b; first = false; } else all.Encapsulate(b);
        }
        return all;
    }

    private static Bounds ToSpace(MeshFilter mf, Transform space)
    {
        Bounds mb = mf.sharedMesh.bounds;
        Bounds b = new Bounds(space.InverseTransformPoint(mf.transform.TransformPoint(mb.center)), Vector3.zero);
        for (int i = 0; i < 8; i++)
        {
            Vector3 c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            b.Encapsulate(space.InverseTransformPoint(mf.transform.TransformPoint(c)));
        }
        return b;
    }

    // Copie uniquement les maillages du prefab (pas de physique ni de script).
    private static GameObject CopyVisuals(GameObject prefab)
    {
        GameObject root = new GameObject();
        Transform src = prefab.transform;
        Quaternion invRot = Quaternion.Inverse(src.rotation);
        Vector3 srcScale = src.lossyScale;
        foreach (MeshRenderer mr in prefab.GetComponentsInChildren<MeshRenderer>(true))
        {
            MeshFilter mf = mr.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null || !mr.enabled) continue;
            GameObject part = new GameObject(mr.name);
            part.transform.SetParent(root.transform, false);
            Vector3 lp = invRot * (mr.transform.position - src.position);
            part.transform.localPosition = new Vector3(lp.x / srcScale.x, lp.y / srcScale.y, lp.z / srcScale.z);
            part.transform.localRotation = invRot * mr.transform.rotation;
            Vector3 s = mr.transform.lossyScale;
            part.transform.localScale = new Vector3(s.x / srcScale.x, s.y / srcScale.y, s.z / srcScale.z);
            part.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
            part.AddComponent<MeshRenderer>().sharedMaterials = mr.sharedMaterials;
        }
        return root;
    }
}
