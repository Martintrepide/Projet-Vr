using UnityEngine;
using UnityEngine.AI;
#if UNITY_EDITOR
using UnityEditor;
#endif

// Animation procédurale des ennemis : aucun clip ni Animator Controller n'est nécessaire.
// Le script remplace la pose en T du modèle par :
// - une marche / course (pieds posés au sol par IK, buste penché, léger balancement) ;
// - une arme tenue à deux mains (IK des bras sur la poignée et le garde-main, doigts refermés) ;
// - une pose accroupie derrière l'abri ;
// - une pose de visée (crosse à l'épaule, canon vers la tête du joueur) avec recul à chaque tir.
// EnemyAI1 pilote les états (SetPose, OnShot, OnDeath) et tire depuis Muzzle (bout du canon).
// Fonctionne avec tout modèle « Humanoid » (ici les personnages Synty).
[DisallowMultipleComponent]
public class EnemyAnimation : MonoBehaviour
{
    const string DefaultWeaponPath = "Assets/ithappy/Weapons_FREE/Prefabs/rifle_001.prefab";

    [Header("Arme tenue (copie visuelle, sans physique)")]
    [SerializeField] private GameObject weaponPrefab;
    [Tooltip("Longueur de l'arme dans les mains de l'ennemi (m).")]
    [SerializeField] private float weaponLength = 0.75f;
    [Tooltip("À cocher si l'arme apparaît à l'envers (canon vers l'ennemi).")]
    [SerializeField] private bool flipWeapon = false;
    [Tooltip("Points de l'arme en coordonnées normalisées : x = le long du canon (-1 crosse, +1 bout), y = hauteur (-1 dessous, +1 dessus).")]
    [SerializeField] private Vector2 muzzlePoint = new Vector2(1.0f, 0.57f);
    [SerializeField] private Vector2 gripPoint = new Vector2(-0.42f, -0.5f);
    [SerializeField] private Vector2 foregripPoint = new Vector2(0.38f, 0.05f);
    [SerializeField] private Vector2 buttPoint = new Vector2(-1f, 0.0f);

    [Header("Marche / course")]
    [SerializeField] private float walkStride = 0.45f;
    [SerializeField] private float runStride = 0.7f;
    [SerializeField] private float runSpeed = 3.5f;
    [SerializeField] private float stepHeight = 0.12f;
    [SerializeField] private float bodyBob = 0.04f;
    [SerializeField] private float runLean = 12f;

    [Header("Abri / visée / tir")]
    [SerializeField] private float crouchDepth = 0.38f;
    [SerializeField] private float crouchLean = 18f;
    [SerializeField] private float poseBlendSpeed = 5f;
    [SerializeField] private float lowReadyPitch = 35f;
    [SerializeField] private float recoilKick = 0.06f;
    [SerializeField] private float recoilAngle = 7f;
    [SerializeField] private float fingerCurl = 55f;

    public Transform Muzzle { get; private set; }
    public Transform WeaponTransform { get; private set; }
    // Temps pour passer de la pose basse / accroupie à la pose de visée.
    public float RaiseTime => 1f / Mathf.Max(0.1f, poseBlendSpeed);

    private Animator animator;
    private NavMeshAgent agent;
    private Player player;
    private bool valid;
    private bool dead;

    // Pose de référence (pose du modèle au chargement).
    private Transform[] skeleton;
    private Quaternion[] bindRotations;
    private Vector3 hipsBindLocalPos;
    private Vector3 hipsBindRoot;
    private float scale = 1f;

    private Transform hips, spine, chest, head;
    private Transform lUpperLeg, lLowerLeg, lFoot, rUpperLeg, rLowerLeg, rFoot;
    private Transform lUpperArm, lLowerArm, lHand, rUpperArm, rLowerArm, rHand;
    private Vector3 lFootBindRoot, rFootBindRoot;
    private Quaternion lFootRotRoot, rFootRotRoot;
    private Vector3 headFwdLocal;

    private HandData leftHandData, rightHandData;

    // Arme : repère local.
    private Vector3 wFwdLocal, wUpLocal, wGripLocal, wForegripLocal, wButtLocal;
    private Quaternion wFrameInv;

    // États pilotés par EnemyAI1.
    private bool wantCover;
    private bool wantAim;
    private float coverW, aimW, recoil;
    private float phase, speedSmoothed;
    private Vector3 lastPos;
    private Vector3 smoothAimDir;

    private class Finger
    {
        public Transform[] bones;
        public Vector3[] dirLocal;
        public bool thumb;
    }

    private class HandData
    {
        public Vector3 fingerLocal;
        public Vector3 palmLocal;
        public Finger[] fingers;
    }

    public void SetPose(bool cover, bool aiming)
    {
        wantCover = cover;
        wantAim = aiming;
    }

    public void OnShot()
    {
        recoil = 1f;
    }

    public void OnDeath()
    {
        dead = true;
    }

    private void Awake()
    {
        animator = GetComponent<Animator>();
        if (animator == null || !animator.isHuman)
        {
            foreach (Animator a in GetComponentsInChildren<Animator>(true))
                if (a.isHuman) { animator = a; break; }
        }
        agent = GetComponent<NavMeshAgent>();

        if (animator == null || !animator.isHuman || animator.avatar == null)
        {
            Debug.LogWarning(name + " : EnemyAnimation demande un modèle « Humanoid » (Animator + Avatar).", this);
            enabled = false;
            return;
        }
        if (animator.runtimeAnimatorController != null)
        {
            // Un vrai contrôleur d'animation est présent : on le laisse faire.
            enabled = false;
            return;
        }

        if (!CacheBones())
        {
            Debug.LogWarning(name + " : os du squelette introuvables, animation procédurale désactivée.", this);
            enabled = false;
            return;
        }

        CaptureBindPose();
        CreateWeapon();
        lastPos = transform.position;
        smoothAimDir = transform.forward;
        valid = true;
    }

    private void Start()
    {
        player = FindAnyObjectByType<Player>();
    }

    // ------------------------------------------------------------------ Squelette

    private bool CacheBones()
    {
        hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        spine = animator.GetBoneTransform(HumanBodyBones.Spine);
        chest = animator.GetBoneTransform(HumanBodyBones.UpperChest);
        if (chest == null) chest = animator.GetBoneTransform(HumanBodyBones.Chest);
        head = animator.GetBoneTransform(HumanBodyBones.Head);

        lUpperLeg = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        lLowerLeg = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
        lFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
        rUpperLeg = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        rLowerLeg = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        rFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);

        lUpperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        lLowerArm = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        lHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
        rUpperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        rLowerArm = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
        rHand = animator.GetBoneTransform(HumanBodyBones.RightHand);

        return hips != null && spine != null && head != null
            && lUpperLeg != null && lLowerLeg != null && lFoot != null
            && rUpperLeg != null && rLowerLeg != null && rFoot != null
            && lUpperArm != null && lLowerArm != null && lHand != null
            && rUpperArm != null && rLowerArm != null && rHand != null;
    }

    private void CaptureBindPose()
    {
        skeleton = hips.GetComponentsInChildren<Transform>(true);
        bindRotations = new Quaternion[skeleton.Length];
        for (int i = 0; i < skeleton.Length; i++)
            bindRotations[i] = skeleton[i].localRotation;

        hipsBindLocalPos = hips.localPosition;
        hipsBindRoot = transform.InverseTransformPoint(hips.position);
        scale = Mathf.Clamp(hipsBindRoot.y / 0.9f, 0.5f, 2f);

        Quaternion invRoot = Quaternion.Inverse(transform.rotation);
        lFootBindRoot = transform.InverseTransformPoint(lFoot.position);
        rFootBindRoot = transform.InverseTransformPoint(rFoot.position);
        lFootRotRoot = invRoot * lFoot.rotation;
        rFootRotRoot = invRoot * rFoot.rotation;
        headFwdLocal = Quaternion.Inverse(head.rotation) * transform.forward;

        leftHandData = BuildHand(false);
        rightHandData = BuildHand(true);
    }

    private HandData BuildHand(bool right)
    {
        Transform hand = right ? rHand : lHand;
        Transform lower = right ? rLowerArm : lLowerArm;
        HumanBodyBones first = right ? HumanBodyBones.RightThumbProximal : HumanBodyBones.LeftThumbProximal;

        HandData data = new HandData();
        data.fingers = new Finger[5];
        for (int f = 0; f < 5; f++)
        {
            Finger finger = new Finger();
            finger.thumb = f == 0;
            finger.bones = new Transform[3];
            finger.dirLocal = new Vector3[3];
            for (int s = 0; s < 3; s++)
                finger.bones[s] = animator.GetBoneTransform((HumanBodyBones)((int)first + f * 3 + s));
            for (int s = 0; s < 3; s++)
            {
                Transform b = finger.bones[s];
                if (b == null) continue;
                Vector3 dir = Vector3.zero;
                if (s < 2 && finger.bones[s + 1] != null) dir = finger.bones[s + 1].position - b.position;
                else if (b.childCount > 0) dir = b.GetChild(0).position - b.position;
                else if (s > 0 && finger.bones[s - 1] != null) dir = b.position - finger.bones[s - 1].position;
                if (dir.sqrMagnitude > 1e-10f)
                    finger.dirLocal[s] = Quaternion.Inverse(b.rotation) * dir.normalized;
            }
            data.fingers[f] = finger;
        }

        Transform index = data.fingers[1].bones[0];
        Transform middle = data.fingers[2].bones[0];
        Transform ring = data.fingers[3].bones[0];
        Transform little = data.fingers[4].bones[0] != null ? data.fingers[4].bones[0] : ring;

        Vector3 fingerDir = middle != null ? middle.position - hand.position
                          : index != null ? index.position - hand.position
                          : hand.position - lower.position;
        fingerDir.Normalize();

        Vector3 palm;
        if (index != null && little != null && index != little)
        {
            Vector3 across = index.position - little.position;
            palm = Vector3.Cross(fingerDir, across).normalized * (right ? 1f : -1f);
        }
        else
        {
            palm = Vector3.Cross(fingerDir, Vector3.Cross(Vector3.down, fingerDir)).normalized;
        }
        if (palm.sqrMagnitude < 1e-6f) palm = Vector3.down;

        data.fingerLocal = Quaternion.Inverse(hand.rotation) * fingerDir;
        data.palmLocal = Quaternion.Inverse(hand.rotation) * palm;
        return data;
    }

    private void RestoreBindPose()
    {
        for (int i = 0; i < skeleton.Length; i++)
            if (skeleton[i] != null) skeleton[i].localRotation = bindRotations[i];
        hips.localPosition = hipsBindLocalPos;
    }

    // ------------------------------------------------------------------ Arme

    private void CreateWeapon()
    {
#if UNITY_EDITOR
        if (weaponPrefab == null) weaponPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultWeaponPath);
#endif
        GameObject w = weaponPrefab != null ? CopyVisuals(weaponPrefab) : BuildFallbackRifle();
        w.name = "Arme (ennemi)";
        w.transform.SetParent(transform, false);
        w.transform.localPosition = Vector3.zero;
        w.transform.localRotation = Quaternion.identity;
        WeaponTransform = w.transform;

        // Boîte englobante de la pièce principale, dans le repère de l'arme.
        Bounds b = new Bounds(new Vector3(0f, 0.03f, 0.15f), new Vector3(0.06f, 0.15f, 0.8f));
        float bestVolume = -1f;
        foreach (MeshFilter mf in w.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            Bounds mb = mf.sharedMesh.bounds;
            Bounds local = new Bounds(w.transform.InverseTransformPoint(mf.transform.TransformPoint(mb.center)), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                local.Encapsulate(w.transform.InverseTransformPoint(mf.transform.TransformPoint(corner)));
            }
            float volume = local.size.x * local.size.y * local.size.z;
            if (volume > bestVolume) { bestVolume = volume; b = local; }
        }

        int axis = 2;
        if (b.size.x > b.size[axis]) axis = 0;
        if (b.size.y > b.size[axis]) axis = 1;
        int upAxis = axis == 1 ? 2 : 1;
        Vector3 fwd = Vector3.zero; fwd[axis] = flipWeapon ? -1f : 1f;
        Vector3 up = Vector3.zero; up[upAxis] = axis == 1 ? -1f : 1f;
        wFwdLocal = fwd;
        wUpLocal = up;
        wFrameInv = Quaternion.Inverse(Quaternion.LookRotation(wFwdLocal, wUpLocal));

        float length = Mathf.Max(0.01f, b.size[axis]);
        w.transform.localScale *= weaponLength * scale / (length * w.transform.localScale.x);

        float ext = b.extents[axis];
        float extUp = b.extents[upAxis];
        System.Func<Vector2, Vector3> point = n => b.center + wFwdLocal * (n.x * ext) + wUpLocal * (n.y * extUp);
        wGripLocal = point(gripPoint);
        wForegripLocal = point(foregripPoint);
        wButtLocal = point(buttPoint);

        Muzzle = new GameObject("Bouche du canon").transform;
        Muzzle.SetParent(w.transform, false);
        Muzzle.localPosition = point(muzzlePoint);
        Muzzle.localRotation = Quaternion.LookRotation(wFwdLocal, wUpLocal);
    }

    // Copie uniquement les maillages du prefab : pas de Rigidbody, collider ni script d'arme du joueur.
    private static GameObject CopyVisuals(GameObject prefab)
    {
        GameObject root = new GameObject();
        Transform src = prefab.transform;
        Quaternion invRot = Quaternion.Inverse(src.rotation);
        Vector3 srcScale = src.lossyScale;
        foreach (MeshRenderer mr in prefab.GetComponentsInChildren<MeshRenderer>(true))
        {
            MeshFilter mf = mr.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null || !mr.enabled || !ActiveUnder(mr.transform, src)) continue;
            GameObject part = new GameObject(mr.name);
            part.transform.SetParent(root.transform, false);
            part.transform.localPosition = invRot * (mr.transform.position - src.position);
            part.transform.localPosition = new Vector3(part.transform.localPosition.x / srcScale.x,
                                                       part.transform.localPosition.y / srcScale.y,
                                                       part.transform.localPosition.z / srcScale.z);
            part.transform.localRotation = invRot * mr.transform.rotation;
            Vector3 s = mr.transform.lossyScale;
            part.transform.localScale = new Vector3(s.x / srcScale.x, s.y / srcScale.y, s.z / srcScale.z);
            part.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
            MeshRenderer r = part.AddComponent<MeshRenderer>();
            r.sharedMaterials = mr.sharedMaterials;
        }
        if (root.transform.childCount == 0)
        {
            Object.Destroy(root);
            return BuildFallbackRifle();
        }
        return root;
    }

    private static bool ActiveUnder(Transform t, Transform root)
    {
        for (Transform c = t; c != null; c = c.parent)
        {
            if (!c.gameObject.activeSelf) return false;
            if (c == root) break;
        }
        return true;
    }

    // Fusil simple en cubes, utilisé seulement si aucun prefab d'arme n'est renseigné.
    private static GameObject BuildFallbackRifle()
    {
        GameObject root = new GameObject();
        Material mat = null;
        AddBox(root, ref mat, new Vector3(0f, 0.05f, 0.05f), new Vector3(0.06f, 0.08f, 0.45f));   // carcasse
        AddBox(root, ref mat, new Vector3(0f, 0.07f, 0.45f), new Vector3(0.025f, 0.025f, 0.35f)); // canon
        AddBox(root, ref mat, new Vector3(0f, 0.03f, -0.28f), new Vector3(0.045f, 0.1f, 0.22f));  // crosse
        AddBox(root, ref mat, new Vector3(0f, -0.04f, -0.1f), new Vector3(0.035f, 0.11f, 0.045f)); // poignée
        AddBox(root, ref mat, new Vector3(0f, -0.04f, 0.08f), new Vector3(0.03f, 0.12f, 0.05f));  // chargeur
        return root;
    }

    private static void AddBox(GameObject root, ref Material mat, Vector3 pos, Vector3 size)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Object.DestroyImmediate(box.GetComponent<Collider>());
        box.transform.SetParent(root.transform, false);
        box.transform.localPosition = pos;
        box.transform.localScale = size;
        MeshRenderer r = box.GetComponent<MeshRenderer>();
        if (mat == null)
        {
            mat = new Material(r.sharedMaterial);
            mat.color = new Color(0.12f, 0.12f, 0.13f);
        }
        r.sharedMaterial = mat;
    }

    // ------------------------------------------------------------------ Mise à jour

    private void LateUpdate()
    {
        if (!valid || dead) return;
        float dt = Mathf.Max(Time.deltaTime, 1e-4f);

        RestoreBindPose();

        Vector3 up = transform.up, fwd = transform.forward, right = transform.right;

        // Vitesse de déplacement (agent NavMesh, sinon déplacement réel).
        Vector3 vel = (agent != null && agent.enabled) ? agent.velocity : (transform.position - lastPos) / dt;
        lastPos = transform.position;
        vel -= Vector3.Dot(vel, up) * up;
        speedSmoothed = Mathf.Lerp(speedSmoothed, vel.magnitude, 1f - Mathf.Exp(-10f * dt));
        float moveW = Mathf.Clamp01(speedSmoothed / 0.4f);
        float runW = Mathf.Clamp01(speedSmoothed / Mathf.Max(0.1f, runSpeed));
        float stride = Mathf.Lerp(walkStride, runStride, runW) * scale;
        phase = Mathf.Repeat(phase + Mathf.PI * speedSmoothed / Mathf.Max(0.05f, stride) * dt, Mathf.PI * 2f);
        Vector3 moveDirLocal = vel.sqrMagnitude > 0.01f ? transform.InverseTransformDirection(vel).normalized : Vector3.forward;
        moveDirLocal.y = 0f;

        // Transitions de pose.
        coverW = Mathf.MoveTowards(coverW, (wantCover && !wantAim) ? 1f : 0f, poseBlendSpeed * dt);
        aimW = Mathf.MoveTowards(aimW, wantAim ? 1f : 0f, poseBlendSpeed * dt);
        recoil = Mathf.MoveTowards(recoil, 0f, 8f * dt);
        float cW = Smooth(coverW) * (1f - moveW);
        float aW = Smooth(aimW);

        // Bassin : balancement de marche, descente en course et accroupissement.
        float sinP = Mathf.Sin(phase), cosP = Mathf.Cos(phase);
        float bob = -bodyBob * scale * sinP * sinP * moveW - 0.08f * scale * runW * moveW;
        hips.position = transform.TransformPoint(hipsBindRoot) + up * (bob - crouchDepth * scale * cW);

        // Buste penché (course, abri).
        float lean = runLean * runW * moveW + crouchLean * cW + 4f * aW;
        if (chest != null && chest != spine)
        {
            spine.rotation = Quaternion.AngleAxis(lean * 0.5f, right) * spine.rotation;
            chest.rotation = Quaternion.AngleAxis(lean * 0.5f, right) * chest.rotation;
        }
        else
        {
            spine.rotation = Quaternion.AngleAxis(lean, right) * spine.rotation;
        }

        // Jambes : cycle de pas, pieds posés par IK.
        float halfStride = stride * 0.5f * moveW;
        Vector3 lLocal = lFootBindRoot + moveDirLocal * (sinP * halfStride) + Vector3.forward * (0.12f * scale * cW);
        Vector3 rLocal = rFootBindRoot - moveDirLocal * (sinP * halfStride) - Vector3.forward * (0.18f * scale * cW);
        Vector3 lTarget = transform.TransformPoint(lLocal) + up * (Mathf.Max(0f, cosP) * stepHeight * scale * moveW);
        Vector3 rTarget = transform.TransformPoint(rLocal) + up * (Mathf.Max(0f, -cosP) * stepHeight * scale * moveW);
        TwoBoneIK(lUpperLeg, lLowerLeg, lFoot, lTarget, lLowerLeg.position + fwd * scale);
        TwoBoneIK(rUpperLeg, rLowerLeg, rFoot, rTarget, rLowerLeg.position + fwd * scale);
        lFoot.rotation = transform.rotation * lFootRotRoot;
        rFoot.rotation = transform.rotation * rFootRotRoot;

        // Cible : la tête du joueur.
        Vector3 aimTarget = player != null ? player.GetHeadPosition() + Vector3.down * 0.25f
                                           : head.position + fwd * 10f;

        // Tête tournée vers le joueur.
        Vector3 toHead = aimTarget - head.position;
        if (toHead.sqrMagnitude > 1e-4f)
        {
            Vector3 lookDir = Vector3.RotateTowards(fwd, toHead.normalized, 70f * Mathf.Deg2Rad, 0f);
            Vector3 headFwd = head.rotation * headFwdLocal;
            float lookW = 0.5f + 0.4f * aW;
            head.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(headFwd, lookDir), lookW) * head.rotation;
        }

        // Arme : pose basse (déplacement, abri) ou épaulée (visée).
        Vector3 shoulderR = rUpperArm.position;
        Vector3 toAim = aimTarget - shoulderR;
        Vector3 aimDir = toAim.sqrMagnitude > 1e-4f
            ? Vector3.RotateTowards(fwd, toAim.normalized, 75f * Mathf.Deg2Rad, 0f) : fwd;
        smoothAimDir = Vector3.Slerp(smoothAimDir, aimDir, 1f - Mathf.Exp(-15f * dt));
        Vector3 lowDir = Quaternion.AngleAxis(lowReadyPitch, right) * (Quaternion.AngleAxis(12f, -up) * fwd);
        Vector3 dir = Vector3.Slerp(lowDir, smoothAimDir, aW).normalized;
        Vector3 pitchAxis = Vector3.Cross(dir, up);
        if (pitchAxis.sqrMagnitude > 1e-6f)
            dir = Quaternion.AngleAxis(recoilAngle * recoil, pitchAxis.normalized) * dir;

        Vector3 buttAim = shoulderR + fwd * (0.05f * scale) - right * (0.07f * scale);
        Vector3 buttLow = shoulderR + fwd * (0.04f * scale) - up * (0.2f * scale) - right * (0.03f * scale);
        Vector3 butt = Vector3.Lerp(buttLow, buttAim, aW) - dir * (recoilKick * scale * recoil);

        Vector3 gunUp = up - Vector3.Dot(up, dir) * dir;
        if (gunUp.sqrMagnitude < 1e-6f) gunUp = -fwd;
        WeaponTransform.rotation = Quaternion.LookRotation(dir, gunUp.normalized) * wFrameInv;
        WeaponTransform.position += butt - WeaponTransform.TransformPoint(wButtLocal);

        Vector3 gF = WeaponTransform.TransformDirection(wFwdLocal).normalized;
        Vector3 gU = WeaponTransform.TransformDirection(wUpLocal).normalized;
        Vector3 gR = Vector3.Cross(gU, gF).normalized;

        // Main droite sur la poignée.
        Vector3 rFinger = (gF * 0.9f - gU * 0.45f).normalized;
        Vector3 rPalm = -gR;
        Vector3 rWrist = WeaponTransform.TransformPoint(wGripLocal) - rFinger * (0.06f * scale) + gR * (0.025f * scale);
        Vector3 rHint = shoulderR + right * (0.3f * scale) - up * (0.4f * scale) - fwd * (0.05f * scale);
        TwoBoneIK(rUpperArm, rLowerArm, rHand, rWrist, rHint);
        AlignHand(rHand, rightHandData, rFinger, rPalm);
        CurlFingers(rHand, rightHandData, fingerCurl);

        // Main gauche sous le garde-main.
        Vector3 lFinger = (gR * 0.8f + gF * 0.5f).normalized;
        Vector3 lPalm = Vector3.Cross(lFinger, Vector3.Cross(gU, lFinger)).normalized;
        Vector3 lWrist = WeaponTransform.TransformPoint(wForegripLocal) - lFinger * (0.06f * scale) - gU * (0.035f * scale);
        Vector3 lHint = lUpperArm.position - up * (0.45f * scale) + right * (0.05f * scale);
        TwoBoneIK(lUpperArm, lLowerArm, lHand, lWrist, lHint);
        AlignHand(lHand, leftHandData, lFinger, lPalm);
        CurlFingers(lHand, leftHandData, fingerCurl * 0.8f);
    }

    private static float Smooth(float t)
    {
        return t * t * (3f - 2f * t);
    }

    // IK à deux os (bras ou jambe), indépendante des axes du squelette.
    private static void TwoBoneIK(Transform a, Transform b, Transform c, Vector3 target, Vector3 hint)
    {
        Vector3 aP = a.position;
        float lab = Vector3.Distance(aP, b.position);
        float lbc = Vector3.Distance(b.position, c.position);
        Vector3 toT = target - aP;
        float dist = toT.magnitude;
        if (dist < 1e-4f || lab < 1e-4f || lbc < 1e-4f) return;
        Vector3 dir = toT / dist;
        dist = Mathf.Clamp(dist, Mathf.Abs(lab - lbc) + 1e-3f, (lab + lbc) * 0.999f);

        float cosA = Mathf.Clamp((lab * lab + dist * dist - lbc * lbc) / (2f * lab * dist), -1f, 1f);
        float sinA = Mathf.Sqrt(1f - cosA * cosA);

        Vector3 h = hint - aP;
        Vector3 bend = h - Vector3.Dot(h, dir) * dir;
        if (bend.sqrMagnitude < 1e-8f)
        {
            Vector3 cur = b.position - aP;
            bend = cur - Vector3.Dot(cur, dir) * dir;
            if (bend.sqrMagnitude < 1e-8f) bend = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.9f ? Vector3.up : Vector3.right);
        }
        bend.Normalize();

        Vector3 elbow = aP + dir * (lab * cosA) + bend * (lab * sinA);
        a.rotation = Quaternion.FromToRotation(b.position - aP, elbow - aP) * a.rotation;
        Vector3 end = aP + dir * dist;
        b.rotation = Quaternion.FromToRotation(c.position - b.position, end - b.position) * b.rotation;
    }

    private static void AlignHand(Transform hand, HandData data, Vector3 fingerDir, Vector3 palmDir)
    {
        Vector3 curF = hand.rotation * data.fingerLocal;
        Vector3 curP = hand.rotation * data.palmLocal;
        if (curF.sqrMagnitude < 1e-6f || curP.sqrMagnitude < 1e-6f || palmDir.sqrMagnitude < 1e-6f) return;
        Quaternion q = Quaternion.LookRotation(fingerDir, palmDir) * Quaternion.Inverse(Quaternion.LookRotation(curF, curP));
        hand.rotation = q * hand.rotation;
    }

    private static void CurlFingers(Transform hand, HandData data, float angle)
    {
        Vector3 palm = hand.rotation * data.palmLocal;
        foreach (Finger f in data.fingers)
        {
            float a = f.thumb ? angle * 0.35f : angle;
            for (int s = 0; s < 3; s++)
            {
                Transform bone = f.bones[s];
                if (bone == null || f.dirLocal[s] == Vector3.zero) continue;
                Vector3 dir = bone.rotation * f.dirLocal[s];
                Vector3 axis = Vector3.Cross(dir, palm);
                if (axis.sqrMagnitude < 1e-6f) continue;
                bone.rotation = Quaternion.AngleAxis(a, axis.normalized) * bone.rotation;
            }
        }
    }
}
