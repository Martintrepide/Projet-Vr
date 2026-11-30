using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

// Arme de base : saisie, munitions, rechargement, recul, effets.
// Rechargement : bouton A ou X pendant que l'arme est tenue (automatique si le chargeur est vide).
// Réserve de munitions : illimitée par défaut (-1) ; limitée en campagne (ResetAmmo / AddMagazines).
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(XRGrabInteractable))]
public class Weapon : MonoBehaviour
{
    [SerializeField] protected float shootingForce;
    [SerializeField] protected Transform bulletSpawn;
    [SerializeField] private float recoilForce;
    [SerializeField] private float damage;

    [Header("Identité")]
    [SerializeField] protected string weaponName = "Pistolet";

    [Header("Munitions")]
    [SerializeField] protected int magazineSize = 12;
    [SerializeField] protected float reloadTime = 1.2f;
    [SerializeField] protected bool autoReloadWhenEmpty = true;
    [SerializeField] protected float fireCooldown = 0.15f;

    [Header("Effets")]
    [SerializeField] protected GameObject muzzleFlashPrefab;      // optionnel : s'ajoute au flash généré
    [SerializeField] protected float muzzleFlashSize = 0.12f;
    [SerializeField] protected AudioClip shotSound;
    [SerializeField] protected AudioClip emptySound;
    [SerializeField] protected AudioClip reloadSound;
    [SerializeField, Range(0f, 1f)] protected float hapticAmplitude = 0.6f;
    [SerializeField] protected float hapticDuration = 0.08f;

    public static readonly List<Weapon> HeldWeapons = new List<Weapon>();

    public string WeaponName => weaponName;
    public int CurrentAmmo { get; protected set; }
    // Balles en réserve hors chargeur ; -1 = illimité.
    public int ReserveAmmo { get; private set; } = -1;
    public bool HasUnlimitedAmmo => ReserveAmmo < 0;
    public bool IsOutOfAmmo => CurrentAmmo <= 0 && ReserveAmmo == 0;
    public int MagazineSize => magazineSize;
    public bool IsReloading { get; private set; }
    public bool IsHeld => interactor != null;
    public Hand HeldHand { get; private set; }
    protected bool TriggerHeld { get; private set; }

    private Rigidbody rigidBody;
    private XRGrabInteractable interactableWeapon;
    private IXRSelectInteractor interactor;
    private InputAction reloadAction;
    private float lastShotTime = -999f;

    protected virtual void Awake()
    {
        interactableWeapon = GetComponent<XRGrabInteractable>();
        rigidBody = GetComponent<Rigidbody>();
        CurrentAmmo = Mathf.Max(1, magazineSize);
        if (bulletSpawn == null)
            bulletSpawn = transform;
        SetupInteractableWeaponEvents();

        reloadAction = new InputAction("Reload", InputActionType.Button);
        reloadAction.AddBinding("<XRController>{LeftHand}/{PrimaryButton}");
        reloadAction.AddBinding("<XRController>{RightHand}/{PrimaryButton}");
        reloadAction.performed += OnReloadPressed;
    }

    protected virtual void OnDestroy()
    {
        HeldWeapons.Remove(this);
        if (reloadAction != null)
        {
            reloadAction.performed -= OnReloadPressed;
            reloadAction.Dispose();
        }
    }

    private void SetupInteractableWeaponEvents()
    {
        interactableWeapon.selectEntered.AddListener(PickUpWeapon);
        interactableWeapon.selectExited.AddListener(DropWeapon);
        interactableWeapon.activated.AddListener(StartShooting);
        interactableWeapon.deactivated.AddListener(StopShooting);
    }

    private void PickUpWeapon(SelectEnterEventArgs args)
    {
        interactor = args.interactorObject;
        HeldHand = Haptics.HandFromTransform(args.interactorObject.transform);
        MeshHidder hidder = args.interactorObject.transform.GetComponentInParent<MeshHidder>();
        if (hidder != null) hidder.Hide();
        if (!HeldWeapons.Contains(this)) HeldWeapons.Add(this);
        reloadAction.Enable();
    }

    private void DropWeapon(SelectExitEventArgs args)
    {
        MeshHidder hidder = args.interactorObject.transform.GetComponentInParent<MeshHidder>();
        if (hidder != null) hidder.Show();
        interactor = null;
        HeldHand = Hand.Unknown;
        TriggerHeld = false;
        HeldWeapons.Remove(this);
        reloadAction.Disable();
        OnTriggerReleased();
    }

    protected virtual void StartShooting(ActivateEventArgs args)
    {
        TriggerHeld = true;
        OnTriggerPulled();
    }

    protected virtual void StopShooting(DeactivateEventArgs args)
    {
        TriggerHeld = false;
        OnTriggerReleased();
    }

    // Appelé quand la gâchette est enfoncée / relâchée. Les armes concrètes surchargent ces méthodes.
    protected virtual void OnTriggerPulled() { }
    protected virtual void OnTriggerReleased() { }

    // Vérifie cadence, rechargement et munitions ; consomme une balle si le tir est possible.
    protected bool TryConsumeAmmo()
    {
        if (IsReloading || Time.time - lastShotTime < fireCooldown)
            return false;
        if (GameManager.Instance != null && GameManager.Instance.State == GameState.GameOver)
            return false;

        if (CurrentAmmo <= 0)
        {
            GameSfx.Play(emptySound != null ? emptySound : GameSfx.Click, bulletSpawn.position, 0.6f, 0f);
            Haptics.Pulse(HeldHand, 0.15f, 0.03f);
            if (autoReloadWhenEmpty)
                Reload();
            return false;
        }

        CurrentAmmo--;
        lastShotTime = Time.time;
        return true;
    }

    protected virtual void Shoot()
    {
        PlayShotEffects();
    }

    protected void PlayShotEffects()
    {
        ApplyRecoil();
        ProceduralFx.MuzzleFlash(bulletSpawn.position, bulletSpawn.forward, muzzleFlashSize);
        if (muzzleFlashPrefab != null)
        {
            GameObject flash = Instantiate(muzzleFlashPrefab, bulletSpawn.position, bulletSpawn.rotation, bulletSpawn);
            Destroy(flash, 1f);
        }
        GameSfx.Play(shotSound != null ? shotSound : DefaultShotSound(), bulletSpawn.position, 0.9f);
        Haptics.Pulse(HeldHand, hapticAmplitude, hapticDuration);
    }

    protected virtual AudioClip DefaultShotSound()
    {
        return GameSfx.Gunshot;
    }

    private void OnReloadPressed(InputAction.CallbackContext ctx)
    {
        Reload();
    }

    public void Reload()
    {
        if (IsReloading || CurrentAmmo >= magazineSize || !isActiveAndEnabled)
            return;
        if (ReserveAmmo == 0)
        {
            // Plus de chargeur de rechange : simple clic à vide.
            GameSfx.Play(emptySound != null ? emptySound : GameSfx.Click, bulletSpawn.position, 0.6f, 0f);
            Haptics.Pulse(HeldHand, 0.1f, 0.03f);
            return;
        }
        StartCoroutine(ReloadCO());
    }

    // Début de partie : chargeur plein et réserve (en chargeurs ; -1 = illimité).
    public void ResetAmmo(int spareMagazines)
    {
        StopAllCoroutines();
        IsReloading = false;
        CurrentAmmo = Mathf.Max(1, magazineSize);
        ReserveAmmo = spareMagazines < 0 ? -1 : spareMagazines * Mathf.Max(1, magazineSize);
    }

    // Munitions ramassées : ajoute des chargeurs à la réserve (sans effet si illimitée).
    public void AddMagazines(int count)
    {
        if (ReserveAmmo < 0 || count <= 0) return;
        ReserveAmmo += count * Mathf.Max(1, magazineSize);
    }

    private IEnumerator ReloadCO()
    {
        IsReloading = true;
        GameSfx.Play(reloadSound != null ? reloadSound : GameSfx.Reload, transform.position, 0.7f, 0f);
        Haptics.Pulse(HeldHand, 0.25f, 0.05f);
        yield return new WaitForSeconds(reloadTime);
        if (ReserveAmmo < 0)
        {
            CurrentAmmo = magazineSize;
        }
        else
        {
            int take = Mathf.Min(magazineSize - CurrentAmmo, ReserveAmmo);
            ReserveAmmo -= take;
            CurrentAmmo += take;
        }
        IsReloading = false;
        Haptics.Pulse(HeldHand, 0.35f, 0.05f);
    }

    private void ApplyRecoil()
    {
        rigidBody.AddRelativeForce(Vector3.back * recoilForce, ForceMode.Impulse);
    }

    public float GetShootingForce()
    {
        return shootingForce;
    }

    public float GetDamage()
    {
        return damage;
    }
}
