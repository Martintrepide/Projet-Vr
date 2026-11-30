using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

public enum GameState { Menu, Playing, GameOver, Victory }

// Boucle de jeu : menu des modes, partie, fin de partie (défaite ou mission réussie), score.
// Menu : choix du mode (Vagues, Campagne, Personnalisé) avec le rayon de la manette + gâchette.
// Fin de partie : gâchette pour rejouer / mission suivante, B ou Y (Échap au clavier) pour revenir au menu.
public class GameManager : MonoBehaviour
{
    public static GameManager Instance { get; private set; }

    [SerializeField] private Player player;
    [SerializeField] private Enemy_Spawner spawner;
    [SerializeField] private string gameTitle = "VR SHOOTER";
    [SerializeField] private float panelDistance = 2.2f;
    [SerializeField] private float inputDelayAfterGameOver = 2f;

    public event Action<GameState> StateChanged;

    public GameState State { get; private set; } = GameState.Menu;
    public int Score { get; private set; }
    public int Kills { get; private set; }
    public int Wave => spawner != null ? spawner.CurrentWave : 0;
    public int BestScore { get; private set; }
    public Player Player => player;
    public Enemy_Spawner Spawner => spawner;
    public GameMode Mode => GameSession.Mode;
    public string ObjectiveText => spawner != null ? spawner.ObjectiveText : "";

    const string BestKey = "VRShooter.BestScore";
    static bool startImmediatelyAfterReload;

    private InputAction startAction;
    private InputAction menuAction;
    private readonly System.Collections.Generic.HashSet<Weapon> ammoReady = new System.Collections.Generic.HashSet<Weapon>();
    private ModeMenu modeMenu;
    private Canvas panel;
    private TextMeshProUGUI panelText;
    private float stateTime;
    private bool panelPlaced;

    private void Awake()
    {
        Instance = this;
        // Les murs low poly sont souvent à une seule face : sans ceci, les rayons qui les touchent par l'arrière passent à travers.
        Physics.queriesHitBackfaces = true;
        if (player == null) player = FindAnyObjectByType<Player>();
        if (spawner == null) spawner = FindAnyObjectByType<Enemy_Spawner>();
        BestScore = PlayerPrefs.GetInt(BestKey, 0);

        startAction = new InputAction("StartGame", InputActionType.Button);
        startAction.AddBinding("<XRController>{LeftHand}/{TriggerButton}");
        startAction.AddBinding("<XRController>{RightHand}/{TriggerButton}");
        startAction.AddBinding("<Keyboard>/enter");
        startAction.performed += OnStartPressed;
        startAction.Enable();

        menuAction = new InputAction("BackToMenu", InputActionType.Button);
        menuAction.AddBinding("<XRController>{LeftHand}/{SecondaryButton}");
        menuAction.AddBinding("<XRController>{RightHand}/{SecondaryButton}");
        menuAction.AddBinding("<Keyboard>/escape");
        menuAction.performed += OnMenuPressed;
        menuAction.Enable();

        BuildPanel();
        modeMenu = new GameObject("Mode Menu").AddComponent<ModeMenu>();
        modeMenu.transform.SetParent(transform, false);
        modeMenu.Init(panelDistance);
        modeMenu.StartRequested += BeginGame;
    }

    private void Start()
    {
        if (player != null) player.Died += OnPlayerDied;
        if (spawner != null)
        {
            spawner.EnemyKilled += OnEnemyKilled;
            spawner.WaveStarted += OnWaveStarted;
            spawner.ObjectiveCompleted += OnObjectiveCompleted;
        }

        if (startImmediatelyAfterReload)
        {
            startImmediatelyAfterReload = false;
            BeginGame();
        }
        else
        {
            SetState(GameState.Menu);
        }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (startAction != null)
        {
            startAction.performed -= OnStartPressed;
            startAction.Dispose();
        }
        if (menuAction != null)
        {
            menuAction.performed -= OnMenuPressed;
            menuAction.Dispose();
        }
        if (player != null) player.Died -= OnPlayerDied;
        if (spawner != null)
        {
            spawner.EnemyKilled -= OnEnemyKilled;
            spawner.WaveStarted -= OnWaveStarted;
            spawner.ObjectiveCompleted -= OnObjectiveCompleted;
        }
    }

    private void Update()
    {
        stateTime += Time.unscaledDeltaTime;
        // Le casque n'est suivi qu'après quelques images : on place le panneau un peu plus tard.
        if (State != GameState.Playing && State != GameState.Menu && (!panelPlaced || stateTime < 0.5f || PanelOutOfView()))
            PlacePanel();
    }

    private void OnStartPressed(InputAction.CallbackContext ctx)
    {
        // Au menu, c'est le menu des modes qui gère la gâchette (bouton visé).
        if (State == GameState.GameOver && stateTime > inputDelayAfterGameOver)
            Restart();
        else if (State == GameState.Victory && stateTime > inputDelayAfterGameOver)
        {
            if (GameSession.Mode == GameMode.Campagne && GameSession.MissionIndex < GameSession.Missions.Count - 1)
                GameSession.MissionIndex++;
            Restart();
        }
    }

    private void OnMenuPressed(InputAction.CallbackContext ctx)
    {
        if ((State == GameState.GameOver || State == GameState.Victory) && stateTime > 0.5f)
            BackToMenu();
    }

    public void BackToMenu()
    {
        startImmediatelyAfterReload = false;
        Scene scene = SceneManager.GetActiveScene();
        if (scene.buildIndex >= 0) SceneManager.LoadScene(scene.buildIndex);
        else SceneManager.LoadScene(scene.name);
    }

    public void BeginGame()
    {
        Score = 0;
        Kills = 0;
        if (player != null) player.ResetHealth();
        ammoReady.Clear();
        SetState(GameState.Playing);
        ApplyPlayerWeapons();
        StartCoroutine(ApplyPlayerWeaponsLater());
        if (spawner != null) spawner.StartSession();
    }

    // Armes du joueur autorisées par la mission (les autres sont retirées du râtelier).
    private void ApplyPlayerWeapons()
    {
        MissionDef m = GameSession.CurrentMission;
        foreach (Weapon w in FindObjectsByType<Weapon>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            bool allowed = m == null || MissionDef.Allows(m.playerWeapons, WeaponKind(w));
            if (w.gameObject.activeSelf != allowed) w.gameObject.SetActive(allowed);
            // Munitions : chargeur plein + réserve de la mission (une seule fois par arme et par partie).
            if (allowed && ammoReady.Add(w))
                w.ResetAmmo(m != null ? m.spareMagazines : -1);
        }
    }

    // Le sniper est ajouté au lancement par un autre script : on repasse un peu plus tard.
    private System.Collections.IEnumerator ApplyPlayerWeaponsLater()
    {
        yield return new WaitForSeconds(0.3f);
        ApplyPlayerWeapons();
    }

    public static string WeaponKind(Weapon w)
    {
        if (w is SniperRifle) return "Sniper";
        if (w is Shotgun) return "Pompe";
        if (w is Rifle) return "Fusil";
        return "Pistolet";
    }

    private void OnObjectiveCompleted()
    {
        if (State != GameState.Playing) return;
        if (spawner != null)
        {
            spawner.StopWaves();
            spawner.ClearEnemies();
        }
        if (GameSession.Mode == GameMode.Campagne) GameSession.MarkMissionDone(GameSession.MissionIndex);
        GameSfx.Play(GameSfx.Reload, Camera.main != null ? Camera.main.transform.position : Vector3.zero, 1f, 0f, 0f);
        SetState(GameState.Victory);
    }

    public void Restart()
    {
        startImmediatelyAfterReload = true;
        Scene scene = SceneManager.GetActiveScene();
        if (scene.buildIndex >= 0) SceneManager.LoadScene(scene.buildIndex);
        else SceneManager.LoadScene(scene.name);
    }

    private void OnPlayerDied()
    {
        if (State != GameState.Playing) return;
        if (spawner != null) spawner.StopWaves();
        if (Score > BestScore && GameSession.Mode == GameMode.Vagues)
        {
            BestScore = Score;
            PlayerPrefs.SetInt(BestKey, BestScore);
            PlayerPrefs.Save();
        }
        SetState(GameState.GameOver);
    }

    private void OnEnemyKilled(EnemyAI1 enemy)
    {
        Kills++;
        Score += enemy.ScoreValue * Mathf.Max(1, Wave);
    }

    private void OnWaveStarted(int wave) { }

    private void SetState(GameState s)
    {
        State = s;
        stateTime = 0f;
        panelPlaced = false;
        panel.gameObject.SetActive(s == GameState.GameOver || s == GameState.Victory);
        if (modeMenu != null)
        {
            if (s == GameState.Menu) modeMenu.Show();
            else modeMenu.Hide();
        }

        MissionDef m = GameSession.CurrentMission;
        string title = m != null ? m.title : "Mode vagues";
        if (s == GameState.GameOver)
            panelText.text = "<size=140%><b>" + (m != null ? "MISSION ÉCHOUÉE" : "PARTIE TERMINÉE") + "</b></size>\n"
                + title + "\n\n"
                + (m == null ? "Vague " + Wave + "   " : "") + "Ennemis abattus : " + Kills + "\n"
                + "Score : " + Score + (m == null ? "   Meilleur : " + BestScore : "") + "\n\n"
                + "<b>Gâchette : réessayer</b>\nB / Y : menu";
        else if (s == GameState.Victory)
        {
            bool next = GameSession.Mode == GameMode.Campagne && GameSession.MissionIndex < GameSession.Missions.Count - 1;
            bool last = GameSession.Mode == GameMode.Campagne && !next;
            panelText.text = "<size=140%><b>" + (last ? "CAMPAGNE TERMINÉE !" : "MISSION RÉUSSIE") + "</b></size>\n"
                + title + "\n\n"
                + "Ennemis abattus : " + Kills + "   Score : " + Score + "\n\n"
                + "<b>Gâchette : " + (next ? "mission suivante" : "rejouer") + "</b>\nB / Y : menu";
        }

        StateChanged?.Invoke(s);
    }

    private void BuildPanel()
    {
        panel = UiFactory.WorldCanvas("Game Panel", null, new Vector2(1.2f, 0.7f));
        UiFactory.Panel(panel.transform, new Color(0f, 0f, 0f, 0.75f));
        panelText = UiFactory.Text(panel.transform, "Text", 52f, TextAlignmentOptions.Center);
    }

    private bool PanelOutOfView()
    {
        Camera cam = Camera.main;
        if (cam == null) return false;
        Vector3 toPanel = panel.transform.position - cam.transform.position;
        return Vector3.Angle(cam.transform.forward, toPanel) > 70f;
    }

    private void PlacePanel()
    {
        Camera cam = Camera.main;
        if (cam == null) return;
        Vector3 fwd = cam.transform.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
        fwd.Normalize();
        panel.transform.position = cam.transform.position + fwd * panelDistance;
        panel.transform.rotation = Quaternion.LookRotation(fwd);
        panelPlaced = true;
    }
}
