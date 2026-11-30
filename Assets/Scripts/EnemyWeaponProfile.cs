using System;
using UnityEngine;

public enum EnemyShotSound { Fusil, Pompe, Lourd }

// Une arme possible pour les ennemis : modèle, prise en main et comportement de tir.
// Les points sont en coordonnées normalisées sur la pièce principale du modèle :
// x = le long du canon (-1 crosse, +1 bout), y = hauteur (-1 dessous, +1 dessus).
[Serializable]
public class EnemyWeaponProfile
{
    public string name = "Fusil";
    public GameObject prefab;
    [Tooltip("Chance relative d'être choisie à l'apparition de l'ennemi.")]
    public float weight = 1f;

    [Header("Modèle et prise en main")]
    [Tooltip("Longueur de l'arme dans les mains de l'ennemi (m).")]
    public float length = 0.75f;
    [Tooltip("Arme de poing : tenue bras tendus, les deux mains sur la poignée.")]
    public bool handgun = false;
    [Tooltip("À cocher si l'arme apparaît à l'envers (canon vers l'ennemi).")]
    public bool flip = false;
    public Vector2 muzzlePoint = new Vector2(1f, 0.57f);
    public Vector2 gripPoint = new Vector2(-0.42f, -0.5f);
    public Vector2 foregripPoint = new Vector2(0.38f, 0.05f);
    public Vector2 buttPoint = new Vector2(-1f, 0f);

    [Header("Tir")]
    [Tooltip("Dégâts d'un tir réussi (avant la difficulté de la vague).")]
    public float damage = 7f;
    [Range(0, 100)] public float accuracy = 35f;
    [Tooltip("Temps entre deux tirs d'une rafale (s).")]
    public float shotInterval = 0.3f;
    public int minShots = 4;
    public int maxShots = 8;
    [Tooltip("Nombre de plombs affichés (pompe). 1 pour une balle.")]
    public int pellets = 1;
    [Tooltip("Dispersion des plombs (degrés).")]
    public float pelletSpread = 0f;
    [Tooltip("Distance au-delà de laquelle les dégâts baissent (pompe). 0 = pas de baisse.")]
    public float falloffDistance = 0f;
    public EnemyShotSound sound = EnemyShotSound.Fusil;
    public float tracerWidth = 0.02f;
}
