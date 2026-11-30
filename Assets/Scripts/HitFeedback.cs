using TMPro;
using UnityEngine;

// Retours de touche pour le joueur : sons non spatialisés (toujours audibles, même de loin),
// vibration de la manette qui tient l'arme et texte flottant au-dessus de l'ennemi.
public static class HitFeedback
{
    const int Rate = 44100;
    static AudioClip headshot, armorPing, armorBreak, bodyTick, killConfirm, sniperShot;

    public static AudioClip HeadshotClip => headshot != null ? headshot : (headshot = BuildHeadshot());
    public static AudioClip ArmorPingClip => armorPing != null ? armorPing : (armorPing = BuildBell("ArmorPing", 0.28f, new[] { 3100f, 4430f, 5230f }, 16f, 0.55f));
    public static AudioClip ArmorBreakClip => armorBreak != null ? armorBreak : (armorBreak = BuildArmorBreak());
    public static AudioClip BodyTickClip => bodyTick != null ? bodyTick : (bodyTick = BuildBell("HitTick", 0.06f, new[] { 1150f }, 70f, 0.45f));
    public static AudioClip KillClip => killConfirm != null ? killConfirm : (killConfirm = BuildKill());
    public static AudioClip SniperShotClip => sniperShot != null ? sniperShot : (sniperShot = BuildSniperShot());

    public static void Headshot(Vector3 point, Weapon weapon, bool killed)
    {
        Play2D(HeadshotClip, 1f);
        if (killed) Play2D(KillClip, 0.8f);
        Haptics.Pulse(weapon != null ? weapon.HeldHand : Hand.Unknown, 1f, 0.18f);
        Popup(killed ? "HEADSHOT !" : "HEADSHOT", point + Vector3.up * 0.25f, new Color(1f, 0.25f, 0.2f), killed ? 1.3f : 1f);
    }

    public static void ArmorHit(Vector3 point, Weapon weapon, bool helmet, bool broke)
    {
        Play2D(broke ? ArmorBreakClip : ArmorPingClip, 0.9f);
        Haptics.Pulse(weapon != null ? weapon.HeldHand : Hand.Unknown, 0.5f, 0.06f);
        if (broke)
            Popup(helmet ? "CASQUE DÉTRUIT" : "GILET DÉTRUIT", point + Vector3.up * 0.25f, new Color(0.75f, 0.85f, 1f), 0.9f);
    }

    public static void BodyHit(Vector3 point, Weapon weapon, bool killed)
    {
        Play2D(BodyTickClip, 0.7f);
        if (killed)
        {
            Play2D(KillClip, 0.7f);
            Haptics.Pulse(weapon != null ? weapon.HeldHand : Hand.Unknown, 0.6f, 0.1f);
        }
    }

    // Son « dans la tête » du joueur : pas d'atténuation avec la distance.
    public static void Play2D(AudioClip clip, float volume)
    {
        Camera cam = Camera.main;
        GameSfx.Play(clip, cam != null ? cam.transform.position : Vector3.zero, volume, 0.02f, 0f);
    }

    // ------------------------------------------------------------------ Texte flottant

    public static void Popup(string text, Vector3 position, Color color, float sizeFactor)
    {
        GameObject go = new GameObject("Popup " + text);
        go.transform.position = position;
        TextMeshPro tmp = go.AddComponent<TextMeshPro>();
        if (tmp.font == null && TMP_Settings.defaultFontAsset != null) tmp.font = TMP_Settings.defaultFontAsset;
        tmp.text = text;
        tmp.color = color;
        tmp.fontStyle = FontStyles.Bold;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.outlineWidth = 0.2f;
        tmp.outlineColor = new Color32(0, 0, 0, 255);
        tmp.rectTransform.sizeDelta = new Vector2(20f, 3f);

        Camera cam = Camera.main;
        float dist = cam != null ? Vector3.Distance(cam.transform.position, position) : 10f;
        // Taille lisible quelle que soit la distance.
        tmp.fontSize = Mathf.Clamp(dist * 0.18f, 1.5f, 9f) * sizeFactor;
        go.AddComponent<FloatingText>().Init(tmp, dist);
    }

    private class FloatingText : MonoBehaviour
    {
        TextMeshPro tmp;
        float born, rise;
        Color baseColor;
        const float Life = 1.1f;

        public void Init(TextMeshPro t, float dist)
        {
            tmp = t;
            born = Time.time;
            baseColor = t.color;
            rise = Mathf.Clamp(dist * 0.04f, 0.3f, 1.5f);
            Face();
        }

        void Update()
        {
            float k = (Time.time - born) / Life;
            if (k >= 1f) { Destroy(gameObject); return; }
            transform.position += Vector3.up * (rise * Time.deltaTime / Life);
            float pop = k < 0.12f ? Mathf.Lerp(0.6f, 1.15f, k / 0.12f) : Mathf.Lerp(1.15f, 1f, Mathf.Clamp01((k - 0.12f) / 0.15f));
            transform.localScale = Vector3.one * pop;
            Color c = baseColor;
            c.a = k < 0.6f ? 1f : Mathf.Lerp(1f, 0f, (k - 0.6f) / 0.4f);
            tmp.color = c;
            Face();
        }

        void Face()
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 d = transform.position - cam.transform.position;
            if (d.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(d, Vector3.up);
        }
    }

    // ------------------------------------------------------------------ Sons générés

    static AudioClip Make(string name, float[] data)
    {
        AudioClip clip = AudioClip.Create(name, data.Length, 1, Rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    static AudioClip BuildBell(string name, float length, float[] freqs, float decay, float gain)
    {
        int n = (int)(Rate * length);
        float[] d = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / Rate;
            float s = 0f;
            for (int k = 0; k < freqs.Length; k++)
                s += Mathf.Sin(2f * Mathf.PI * freqs[k] * t) / (k + 1);
            float attack = Mathf.Clamp01(t * 800f);
            d[i] = gain * attack * Mathf.Exp(-decay * t) * s;
        }
        return Make(name, d);
    }

    // « Ding » aigu + craquement sec.
    static AudioClip BuildHeadshot()
    {
        float length = 0.5f;
        int n = (int)(Rate * length);
        float[] d = new float[n];
        System.Random rng = new System.Random(7);
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / Rate;
            float attack = Mathf.Clamp01(t * 1000f);
            float bell = (Mathf.Sin(2f * Mathf.PI * 1568f * t) + 0.6f * Mathf.Sin(2f * Mathf.PI * 2349f * t)
                        + 0.3f * Mathf.Sin(2f * Mathf.PI * 3136f * t)) * Mathf.Exp(-7f * t);
            float crack = (float)(rng.NextDouble() * 2.0 - 1.0) * Mathf.Exp(-70f * t);
            float thump = Mathf.Sin(2f * Mathf.PI * 110f * t) * Mathf.Exp(-25f * t);
            d[i] = Mathf.Clamp(attack * (0.42f * bell + 0.5f * crack + 0.45f * thump), -1f, 1f);
        }
        return Make("Headshot", d);
    }

    static AudioClip BuildArmorBreak()
    {
        float length = 0.45f;
        int n = (int)(Rate * length);
        float[] d = new float[n];
        System.Random rng = new System.Random(11);
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / Rate;
            float ping = (Mathf.Sin(2f * Mathf.PI * 2600f * t) + 0.7f * Mathf.Sin(2f * Mathf.PI * 3710f * t)) * Mathf.Exp(-10f * t);
            float clatter = (float)(rng.NextDouble() * 2.0 - 1.0) * Mathf.Exp(-12f * t) * (0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * 30f * t));
            d[i] = Mathf.Clamp(0.4f * ping + 0.45f * clatter, -1f, 1f);
        }
        return Make("ArmorBreak", d);
    }

    // Confirmation d'élimination : coup sourd grave + note.
    static AudioClip BuildKill()
    {
        float length = 0.4f;
        int n = (int)(Rate * length);
        float[] d = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / Rate;
            float thud = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(120f, 55f, t / length) * t) * Mathf.Exp(-9f * t);
            float note = Mathf.Sin(2f * Mathf.PI * 784f * t) * Mathf.Exp(-12f * t) * Mathf.Clamp01((t - 0.05f) * 400f);
            d[i] = Mathf.Clamp(0.7f * thud + 0.3f * note, -1f, 1f);
        }
        return Make("Kill", d);
    }

    // Détonation grave et longue du sniper.
    static AudioClip BuildSniperShot()
    {
        float length = 1.1f;
        int n = (int)(Rate * length);
        float[] d = new float[n];
        System.Random rng = new System.Random(3);
        float low = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / Rate;
            float white = (float)(rng.NextDouble() * 2.0 - 1.0);
            low += 0.12f * (white - low);
            float crack = white * Mathf.Exp(-90f * t);
            float body = low * Mathf.Exp(-4.5f * t) * 2.2f;
            float boom = Mathf.Sin(2f * Mathf.PI * 55f * t) * Mathf.Exp(-6f * t);
            d[i] = Mathf.Clamp(0.55f * crack + 0.6f * body + 0.6f * boom, -1f, 1f);
        }
        return Make("SniperShot", d);
    }
}
