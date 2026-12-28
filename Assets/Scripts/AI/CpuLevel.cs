using System;
using UnityEngine;

/// <summary>
/// How one CPU level plays (dic 2026, 5 levels). Every level moves every knob
/// at once, so they feel clearly apart; none of them cheats: level 5 sees
/// exactly what a human sees, it only reacts sooner and errs less.
/// </summary>
[Serializable]
public struct CpuLevelSettings
{
    [Tooltip("Segundos entre que cambia la situación y la CPU actúa sobre su nuevo plan.")]
    [Min(0f)] public float reactionTime;

    [Tooltip("Cada cuánto vuelve a elegir intención y objetivo (s).")]
    [Min(0.02f)] public float decisionInterval;

    [Tooltip("Fracción de la reacción que tarda en seguir con lo que él mismo provocó (subir a la pieza que acaba de colocar, seguir tras aterrizar): eso no le sorprende.")]
    [Range(0f, 1f)] public float reflexFactor;

    [Tooltip("Error al elegir dónde despegar (unidades, ±). Mucho error = a veces no llega o se pasa del escalón.")]
    [Min(0f)] public float aimError;

    [Tooltip("Retraso aleatorio al saltar (s, 0..este valor).")]
    [Min(0f)] public float jumpJitter;

    [Tooltip("Probabilidad por decisión de elegir un objetivo peor que el mejor.")]
    [Range(0f, 1f)] public float mistakeChance;

    [Tooltip("Probabilidad por salto de soltar el botón antes de tiempo (salto corto).")]
    [Range(0f, 1f)] public float shortHopChance;

    [Tooltip("Pausa antes de colocar su pieza (s): duda.")]
    [Min(0f)] public float placeHesitation;

    [Tooltip("Por debajo de esta altura en pantalla (0 = borde inferior, 1 = superior) se siente en peligro y huye hacia arriba. Demasiado alto le sienta mal: huyendo solo busca pasos cortos y deja de pelear y de ir a por huevos.")]
    [Range(0f, 1f)] public float dangerHeight;

    [Tooltip("Ganas de pelear: cuánto vale para él ir a patear a un rival frente a seguir subiendo, cuántas patadas da y si aprovecha las que le quedan a mano. 0 = nunca busca pelea.")]
    [Range(0f, 1f)] public float aggression;

    [Tooltip("Probabilidad de darse cuenta de cada peligro (bomba, yunque, POW, papa caliente de otro, súper patada cargada, pieza con moco).")]
    [Range(0f, 1f)] public float caution;

    [Tooltip("Lo bien que elige el momento de usar su ítem. Bajo = lo gasta en cuanto lo tiene y sin apuntar.")]
    [Range(0f, 1f)] public float itemSkill;
}

/// <summary>Built-in table for levels 1..5, used when no <see cref="CpuTuningSO"/> is assigned.</summary>
public static class CpuLevels
{
    public const int Min = 1;
    public const int Max = 5;
    public const int Default = 3;

    public static readonly CpuLevelSettings[] Defaults =
    {
        // 1: torpe. Tarda, duda y a veces se cae solo; solo huye ya muy abajo.
        new CpuLevelSettings { reactionTime = 0.5f, decisionInterval = 1.6f, reflexFactor = 0.45f,
            aimError = 0.95f, jumpJitter = 0.16f, mistakeChance = 0.45f, shortHopChance = 0.32f,
            placeHesitation = 0.75f, dangerHeight = 0.18f, aggression = 0.1f,
            caution = 0.35f, itemSkill = 0.1f },
        // 2
        new CpuLevelSettings { reactionTime = 0.36f, decisionInterval = 1f, reflexFactor = 0.4f,
            aimError = 0.65f, jumpJitter = 0.1f, mistakeChance = 0.3f, shortHopChance = 0.16f,
            placeHesitation = 0.5f, dangerHeight = 0.22f, aggression = 0.3f,
            caution = 0.55f, itemSkill = 0.35f },
        // 3: normal. Lee el tercio inferior a tiempo.
        new CpuLevelSettings { reactionTime = 0.25f, decisionInterval = 0.65f, reflexFactor = 0.4f,
            aimError = 0.42f, jumpJitter = 0.07f, mistakeChance = 0.18f, shortHopChance = 0.08f,
            placeHesitation = 0.36f, dangerHeight = 0.25f, aggression = 0.5f,
            caution = 0.75f, itemSkill = 0.6f },
        // 4
        new CpuLevelSettings { reactionTime = 0.13f, decisionInterval = 0.4f, reflexFactor = 0.33f,
            aimError = 0.22f, jumpJitter = 0.03f, mistakeChance = 0.06f, shortHopChance = 0.02f,
            placeHesitation = 0.15f, dangerHeight = 0.23f, aggression = 0.7f,
            caution = 0.9f, itemSkill = 0.85f },
        // 5: buen jugador. No falla y apenas duda; trepa tan rápido que no necesita huir antes.
        new CpuLevelSettings { reactionTime = 0.06f, decisionInterval = 0.25f, reflexFactor = 0.25f,
            aimError = 0.06f, jumpJitter = 0.01f, mistakeChance = 0f, shortHopChance = 0f,
            placeHesitation = 0.03f, dangerHeight = 0.22f, aggression = 0.9f,
            caution = 1f, itemSkill = 1f },
    };

    public static int Clamp(int level) => Mathf.Clamp(level, Min, Max);

    /// <summary>Settings for <paramref name="level"/> (1..5): from <paramref name="tuning"/> when given, else the table.</summary>
    public static CpuLevelSettings Get(int level, CpuTuningSO tuning = null)
    {
        int i = Clamp(level) - 1;
        if (tuning != null && tuning.levels != null && i < tuning.levels.Length)
            return tuning.levels[i];
        return Defaults[i];
    }
}
