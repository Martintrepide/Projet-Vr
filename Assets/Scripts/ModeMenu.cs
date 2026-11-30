using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Menu de départ en VR : choix du mode (Vagues, Campagne, Personnalisé) et de ses réglages.
// On vise un bouton avec une manette (rayon) et on valide avec la gâchette.
// Sur PC (tests dans l'éditeur sans casque), le clic souris fonctionne aussi.
public class ModeMenu : MonoBehaviour
{
    const float PixelsPerMeter = 1000f;
    static readonly Vector2 CanvasSize = new Vector2(1400f, 1100f);

    static readonly Color ButtonColor = new Color(0.16f, 0.2f, 0.26f, 0.95f);
    static readonly Color HoverColor = new Color(0.3f, 0.55f, 0.85f, 1f);
    static readonly Color AccentColor = new Color(0.15f, 0.5f, 0.25f, 0.95f);
    static readonly Color OnColor = new Color(0.2f, 0.55f, 0.3f, 0.95f);
    static readonly Color OffColor = new Color(0.35f, 0.18f, 0.18f, 0.95f);

    public event Action StartRequested;

    private Canvas canvas;
    private RectTransform content;
    private float distance = 2f;
    private bool visible;
    private bool placed;
    private float shownAt;

    private class MenuButton
    {
        public Image image;
        public Color baseColor;
        public Action onClick;
        public Collider collider;
    }

    private readonly List<MenuButton> buttons = new List<MenuButton>();
    private readonly Dictionary<Collider, MenuButton> byCollider = new Dictionary<Collider, MenuButton>();

    private Transform[] hands = new Transform[2];
    private LineRenderer[] rays = new LineRenderer[2];
    private MenuButton[] hovered = new MenuButton[2];
    private MenuButton mouseHover;
    private InputAction leftTrigger, rightTrigger;

    // ------------------------------------------------------------------ Cycle de vie

    public void Init(float panelDistance)
    {
        distance = panelDistance;
        canvas = UiFactory.WorldCanvas("Menu des modes", transform, CanvasSize / PixelsPerMeter, PixelsPerMeter);
        UiFactory.Panel(canvas.transform, new Color(0.02f, 0.03f, 0.05f, 0.88f));
        GameObject c = new GameObject("Contenu", typeof(RectTransform));
        c.transform.SetParent(canvas.transform, false);
        content = (RectTransform)c.transform;
        UiFactory.Stretch(content);

        leftTrigger = new InputAction("MenuLeft", InputActionType.Button, "<XRController>{LeftHand}/{TriggerButton}");
        rightTrigger = new InputAction("MenuRight", InputActionType.Button, "<XRController>{RightHand}/{TriggerButton}");
        leftTrigger.performed += _ => Press(0);
        rightTrigger.performed += _ => Press(1);

        for (int i = 0; i < 2; i++)
        {
            GameObject r = new GameObject(i == 0 ? "Rayon menu G" : "Rayon menu D");
            r.transform.SetParent(transform, false);
            LineRenderer lr = r.AddComponent<LineRenderer>();
            lr.sharedMaterial = ProceduralFx.Material;
            lr.positionCount = 2;
            lr.useWorldSpace = true;
            lr.startWidth = 0.006f;
            lr.endWidth = 0.002f;
            lr.startColor = new Color(0.5f, 0.8f, 1f, 0.9f);
            lr.endColor = new Color(0.5f, 0.8f, 1f, 0.2f);
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.enabled = false;
            rays[i] = lr;
        }
        Hide();
    }

    public void Show()
    {
        visible = true;
        placed = false;
        shownAt = Time.unscaledTime;
        canvas.gameObject.SetActive(true);
        leftTrigger.Enable();
        rightTrigger.Enable();
        ShowMain();
    }

    public void Hide()
    {
        visible = false;
        if (canvas != null) canvas.gameObject.SetActive(false);
        if (leftTrigger != null) { leftTrigger.Disable(); rightTrigger.Disable(); }
        foreach (LineRenderer lr in rays) if (lr != null) lr.enabled = false;
    }

    private void OnDestroy()
    {
        leftTrigger?.Dispose();
        rightTrigger?.Dispose();
    }

    private void Update()
    {
        if (!visible) return;
        // Le casque n'est suivi qu'après quelques images : on place le menu un peu plus tard.
        if (!placed || Time.unscaledTime - shownAt < 0.5f || OutOfView()) Place();
        UpdatePointers();
        UpdateMouse();
    }

    // ------------------------------------------------------------------ Placement

    private void Place()
    {
        Camera cam = Camera.main;
        if (cam == null) return;
        Vector3 fwd = cam.transform.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
        fwd.Normalize();
        canvas.transform.position = cam.transform.position + fwd * distance + Vector3.down * 0.1f;
        canvas.transform.rotation = Quaternion.LookRotation(fwd);
        placed = true;
    }

    private bool OutOfView()
    {
        Camera cam = Camera.main;
        if (cam == null) return false;
        return Vector3.Angle(cam.transform.forward, canvas.transform.position - cam.transform.position) > 75f;
    }

    // ------------------------------------------------------------------ Pointage

    private void UpdatePointers()
    {
        for (int i = 0; i < 2; i++)
        {
            if (hands[i] == null)
            {
                GameObject h = GameObject.Find(i == 0 ? "Left Controller" : "Right Controller");
                if (h != null) hands[i] = h.transform;
            }
            MenuButton hit = null;
            LineRenderer lr = rays[i];
            if (hands[i] != null && hands[i].gameObject.activeInHierarchy)
            {
                Vector3 o = hands[i].position, d = hands[i].forward;
                Vector3 end = o + d * 4f;
                RaycastHit rh;
                if (Physics.Raycast(o, d, out rh, 10f, 1 << 2, QueryTriggerInteraction.Collide) && byCollider.TryGetValue(rh.collider, out hit))
                    end = rh.point;
                else if (Vector3.Distance(o, canvas.transform.position) < distance * 2.5f)
                {
                    // Le rayon s'arrête sur le panneau même hors bouton.
                    Plane p = new Plane(-canvas.transform.forward, canvas.transform.position);
                    float t;
                    if (p.Raycast(new Ray(o, d), out t) && t < 10f) end = o + d * t;
                }
                lr.enabled = true;
                lr.SetPosition(0, o);
                lr.SetPosition(1, end);
            }
            else lr.enabled = false;
            hovered[i] = hit;
        }
        RefreshHighlights();
    }

    private void UpdateMouse()
    {
        Mouse m = Mouse.current;
        Camera cam = Camera.main;
        mouseHover = null;
        if (m == null || cam == null) return;
        Ray ray = cam.ScreenPointToRay(m.position.ReadValue());
        RaycastHit rh;
        if (Physics.Raycast(ray, out rh, 20f, 1 << 2, QueryTriggerInteraction.Collide))
            byCollider.TryGetValue(rh.collider, out mouseHover);
        if (m.leftButton.wasPressedThisFrame && mouseHover != null) Click(mouseHover);
        RefreshHighlights();
    }

    private void RefreshHighlights()
    {
        foreach (MenuButton b in buttons)
        {
            bool h = b == hovered[0] || b == hovered[1] || b == mouseHover;
            b.image.color = h ? HoverColor : b.baseColor;
        }
    }

    private void Press(int hand)
    {
        if (!visible || Time.unscaledTime - shownAt < 0.4f) return;
        MenuButton b = hovered[hand];
        if (b != null) Click(b);
    }

    private void Click(MenuButton b)
    {
        GameSfx.Play(GameSfx.Click, canvas.transform.position, 0.8f, 0f, 0f);
        Haptics.Pulse(Hand.Unknown, 0.3f, 0.04f);
        b.onClick?.Invoke();
    }

    // ------------------------------------------------------------------ Pages

    private void Clear()
    {
        foreach (Transform t in content) Destroy(t.gameObject);
        buttons.Clear();
        byCollider.Clear();
        hovered[0] = hovered[1] = null;
        mouseHover = null;
    }

    private void ShowMain()
    {
        Clear();
        Label("<b>VR SHOOTER</b>", new Vector2(0, 430), new Vector2(1300, 120), 90);
        Label("Visez un bouton avec la manette et appuyez sur la gâchette", new Vector2(0, 340), new Vector2(1300, 60), 34, new Color(0.75f, 0.8f, 0.9f));

        Button("<b>VAGUES</b>\n<size=55%>Survivez à des vagues d'ennemis de plus en plus fortes</size>",
               new Vector2(0, 170), new Vector2(1000, 160), () => Launch(GameMode.Vagues), AccentColor, 60);
        Button("<b>CAMPAGNE</b>\n<size=55%>" + GameSession.Missions.Count + " missions variées, armes imposées</size>",
               new Vector2(0, -10), new Vector2(1000, 160), ShowCampaign, ButtonColor, 60);
        Button("<b>PERSONNALISÉ</b>\n<size=55%>Choisissez ennemis, armes, vie et difficulté</size>",
               new Vector2(0, -190), new Vector2(1000, 160), ShowCustom, ButtonColor, 60);

        int best = GameManager.Instance != null ? GameManager.Instance.BestScore : 0;
        int done = 0;
        for (int i = 0; i < GameSession.Missions.Count; i++) if (GameSession.IsMissionDone(i)) done++;
        Label("Meilleur score (vagues) : " + best + "     Missions réussies : " + done + "/" + GameSession.Missions.Count,
              new Vector2(0, -380), new Vector2(1300, 60), 34, new Color(0.75f, 0.8f, 0.9f));
        Label("Stick : se téléporter   A / X : recharger   B / Y : grenade (relâcher pour lancer)", new Vector2(0, -450), new Vector2(1300, 50), 30, new Color(0.6f, 0.65f, 0.75f));
    }

    private void ShowCampaign()
    {
        Clear();
        Label("<b>CAMPAGNE</b>", new Vector2(0, 470), new Vector2(1300, 100), 70);
        int n = GameSession.Missions.Count;
        float top = 360f, step = Mathf.Min(115f, 760f / Mathf.Max(1, n));
        for (int i = 0; i < n; i++)
        {
            int index = i;
            MissionDef m = GameSession.Missions[i];
            string status = GameSession.IsMissionDone(i) ? "  <color=#7CFF7C>(réussie)</color>" : "";
            Button("<b>" + m.title + "</b>" + status + "\n<size=60%>" + m.ObjectiveLabel() + "  –  " + WeaponsText(m.playerWeapons) + "</size>",
                   new Vector2(0, top - i * step), new Vector2(1150, step - 15f), () => ShowBriefing(index), ButtonColor, 40);
        }
        Button("Retour", new Vector2(0, -470), new Vector2(400, 90), ShowMain, OffColor, 40);
    }

    private void ShowBriefing(int index)
    {
        Clear();
        MissionDef m = GameSession.Missions[index];
        Label("<b>" + m.title + "</b>", new Vector2(0, 420), new Vector2(1300, 100), 64);
        Label(m.briefing, new Vector2(0, 260), new Vector2(1200, 180), 40);
        string details =
            "<b>Objectif :</b> " + m.ObjectiveLabel() + "\n" +
            "<b>Vos armes :</b> " + WeaponsText(m.playerWeapons) + "\n" +
            "<b>Armes ennemies :</b> " + WeaponsText(m.enemyWeapons) + "\n" +
            "<b>Munitions :</b> " + (m.spareMagazines < 0 ? "illimitées" : m.spareMagazines + " chargeurs de rechange par arme") + "\n" +
            "<b>Difficulté :</b> " + GameSession.Label(m.difficulty) + "    <b>Protections :</b> " + GameSession.Label(m.armor);
        Label(details, new Vector2(0, 10), new Vector2(1200, 300), 36, new Color(0.85f, 0.9f, 1f), TextAlignmentOptions.Left);

        Button("<b>LANCER LA MISSION</b>", new Vector2(160, -330), new Vector2(560, 120), () =>
        {
            GameSession.MissionIndex = index;
            Launch(GameMode.Campagne);
        }, AccentColor, 46);
        Button("Retour", new Vector2(-330, -330), new Vector2(300, 120), ShowCampaign, OffColor, 40);
    }

    private void ShowCustom()
    {
        Clear();
        CustomSettings s = GameSession.Custom;
        Label("<b>PERSONNALISÉ</b>", new Vector2(0, 480), new Vector2(1300, 100), 64);

        float y = 380f, step = 88f;
        Stepper("Nombre d'ennemis", s.totalEnemies.ToString(), y,
            () => { s.totalEnemies = Mathf.Max(1, s.totalEnemies - (s.totalEnemies > 10 ? 5 : 1)); ShowCustom(); },
            () => { s.totalEnemies = Mathf.Min(100, s.totalEnemies + (s.totalEnemies >= 10 ? 5 : 1)); ShowCustom(); });
        y -= step;
        Stepper("Ennemis en même temps", s.maxAlive.ToString(), y,
            () => { s.maxAlive = Mathf.Max(1, s.maxAlive - 1); ShowCustom(); },
            () => { s.maxAlive = Mathf.Min(12, s.maxAlive + 1); ShowCustom(); });
        y -= step;
        Stepper("Vie des ennemis", s.healthPercent + " %", y,
            () => { s.healthPercent = Mathf.Max(25, s.healthPercent - 25); ShowCustom(); },
            () => { s.healthPercent = Mathf.Min(500, s.healthPercent + 25); ShowCustom(); });
        y -= step;
        Stepper("Difficulté (précision, dégâts)", GameSession.Label(s.difficulty), y,
            () => { s.difficulty = (EnemyDifficulty)Mathf.Max(0, (int)s.difficulty - 1); ShowCustom(); },
            () => { s.difficulty = (EnemyDifficulty)Mathf.Min(3, (int)s.difficulty + 1); ShowCustom(); });
        y -= step;
        Stepper("Casques et gilets", GameSession.Label(s.armor), y,
            () => { s.armor = (ArmorLevel)Mathf.Max(0, (int)s.armor - 1); ShowCustom(); },
            () => { s.armor = (ArmorLevel)Mathf.Min(3, (int)s.armor + 1); ShowCustom(); });
        y -= step;

        Label("Armes ennemies", new Vector2(-420, y), new Vector2(420, 80), 36, Color.white, TextAlignmentOptions.Left);
        for (int i = 0; i < 4; i++)
        {
            int w = i;
            bool on = s.enemyWeapons[i];
            Button(GameSession.EnemyWeaponNames[i], new Vector2(-30 + i * 170, y), new Vector2(155, 75), () =>
            {
                s.enemyWeapons[w] = !s.enemyWeapons[w];
                bool any = false;
                foreach (bool b in s.enemyWeapons) any |= b;
                if (!any) s.enemyWeapons[w] = true; // au moins une arme
                ShowCustom();
            }, on ? OnColor : OffColor, 32);
        }
        y -= step;

        Toggle("Vos armes", s.playerAllWeapons ? "Toutes" : "Pistolet seul", y, s.playerAllWeapons,
               () => { s.playerAllWeapons = !s.playerAllWeapons; ShowCustom(); });
        y -= step;
        Toggle("Kits de soins", s.medkits ? "Oui" : "Non", y, s.medkits,
               () => { s.medkits = !s.medkits; ShowCustom(); });
        y -= step;
        Toggle("Grenades", s.grenades ? "Oui" : "Non", y, s.grenades,
               () => { s.grenades = !s.grenades; ShowCustom(); });

        Button("<b>LANCER</b>", new Vector2(170, -480), new Vector2(520, 100), () =>
        {
            s.Save();
            Launch(GameMode.Personnalise);
        }, AccentColor, 46);
        Button("Retour", new Vector2(-320, -480), new Vector2(300, 100), () => { s.Save(); ShowMain(); }, OffColor, 40);
    }

    private void Launch(GameMode mode)
    {
        GameSession.Mode = mode;
        StartRequested?.Invoke();
    }

    private static string WeaponsText(string[] list)
    {
        return list == null || list.Length == 0 ? "toutes" : string.Join(", ", list);
    }

    // ------------------------------------------------------------------ Éléments

    private void Stepper(string label, string value, float y, Action minus, Action plus)
    {
        Label(label, new Vector2(-420, y), new Vector2(520, 80), 36, Color.white, TextAlignmentOptions.Left);
        Button("−", new Vector2(70, y), new Vector2(90, 75), minus, ButtonColor, 50);
        Label("<b>" + value + "</b>", new Vector2(270, y), new Vector2(290, 80), 40);
        Button("+", new Vector2(470, y), new Vector2(90, 75), plus, ButtonColor, 50);
    }

    private void Toggle(string label, string value, float y, bool on, Action toggle)
    {
        Label(label, new Vector2(-420, y), new Vector2(520, 80), 36, Color.white, TextAlignmentOptions.Left);
        Button(value, new Vector2(270, y), new Vector2(490, 75), toggle, on ? OnColor : OffColor, 36);
    }

    private TextMeshProUGUI Label(string text, Vector2 pos, Vector2 size, float fontSize)
    {
        return Label(text, pos, size, fontSize, Color.white, TextAlignmentOptions.Center);
    }

    private TextMeshProUGUI Label(string text, Vector2 pos, Vector2 size, float fontSize, Color color,
                                  TextAlignmentOptions align = TextAlignmentOptions.Center)
    {
        GameObject go = new GameObject("Texte", typeof(RectTransform));
        go.transform.SetParent(content, false);
        RectTransform rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        TextMeshProUGUI t = go.AddComponent<TextMeshProUGUI>();
        t.text = text;
        t.fontSize = fontSize;
        t.color = color;
        t.alignment = align;
        t.raycastTarget = false;
        t.richText = true;
        t.textWrappingMode = TextWrappingModes.Normal;
        return t;
    }

    private void Button(string text, Vector2 pos, Vector2 size, Action onClick, Color color, float fontSize)
    {
        GameObject go = new GameObject("Bouton", typeof(RectTransform));
        go.layer = 2; // Ignore Raycast : invisible pour la téléportation et les tirs
        go.transform.SetParent(content, false);
        RectTransform rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        Image img = go.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = false;

        BoxCollider box = go.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = new Vector3(size.x, size.y, 30f);

        TextMeshProUGUI t = Label(text, Vector2.zero, size - new Vector2(20f, 10f), fontSize);
        t.transform.SetParent(go.transform, false);

        MenuButton b = new MenuButton { image = img, baseColor = color, onClick = onClick, collider = box };
        buttons.Add(b);
        byCollider[box] = b;
    }
}
