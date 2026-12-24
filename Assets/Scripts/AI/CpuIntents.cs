/// <summary>Where the CPU stands against its rivals, by height.</summary>
public enum CpuRank { Behind, Even, Ahead }

/// <summary>
/// What the CPU perceives this tick. Only things a human player can see on
/// screen: no peeking at the next piece or at anyone's input.
/// </summary>
public struct CpuSenses
{
    public UnityEngine.Vector2 Position;
    public float FeetY;
    public bool  Grounded;
    public float ViewLeft, ViewRight, ViewBottom, ViewTop;

    /// <summary>Feet height on screen: 0 = bottom edge (death), 1 = top edge.</summary>
    public float HeightInView;

    /// <summary>In the danger strip at the bottom (how high it goes depends on the level): get up, whatever it takes.</summary>
    public bool Urgent;

    public CpuRank Rank;

    /// <summary>My feet minus the highest rival's (positive = ahead). 0 with no rivals.</summary>
    public float Lead;

    public float ViewCentreX => (ViewLeft + ViewRight) * 0.5f;
}

/// <summary>
/// One thing the CPU may want to do (utility AI). Every decision each intent
/// adds its options, all scored in the same currency — units of height gained,
/// or what the intent says its goal is worth in them, minus the seconds it
/// takes — and the best one runs. So a fight or an egg wins only when it is
/// worth more than the climb it delays, and the situation (height on screen,
/// rank against the others, items) moves what each thing is worth.
///
/// To add one: a subclass here and a line in CpuBrain's list. The last in the
/// list goes last on purpose: climbing looks for a way out when nobody,
/// itself included, has found anything to do.
/// </summary>
public abstract class CpuIntent
{
    /// <summary>What F3 shows.</summary>
    public abstract string Name { get; }
    public abstract void AddOptions(CpuBrain brain, in CpuSenses senses);
}

/// <summary>A bomb charging next to it, the anvil coming down on it: out of there.</summary>
public sealed class CpuDodgeIntent : CpuIntent
{
    public override string Name => "Esquivar";
    public override void AddOptions(CpuBrain brain, in CpuSenses senses) => brain.AddDodgeOptions(senses);
}

/// <summary>
/// Go and kick a rival. Worth as much as climbing when they are even, less
/// when it is behind, and everything while it carries the hot potato (kicking
/// is the only way to hand it over) or a super kick is running out.
/// </summary>
public sealed class CpuAttackIntent : CpuIntent
{
    public override string Name => "Atacar";
    public override void AddOptions(CpuBrain brain, in CpuSenses senses)
    {
        brain.AddAttackOptions(senses);
        brain.AddSabotageOptions(senses);
    }
}

/// <summary>Break an egg that is reasonably near, for its item. Never while fleeing the bottom.</summary>
public sealed class CpuEggIntent : CpuIntent
{
    public override string Name => "Huevo";
    public override void AddOptions(CpuBrain brain, in CpuSenses senses)
    {
        if (!senses.Urgent) brain.AddEggOptions(senses);
    }
}

/// <summary>
/// Go up, by the existing pieces or by placing its own as a step. In the
/// danger strip time costs more and it neither hesitates nor picks carelessly.
/// </summary>
public sealed class CpuClimbIntent : CpuIntent
{
    public override string Name => "Trepar";
    public override void AddOptions(CpuBrain brain, in CpuSenses senses) => brain.AddClimbOptions(senses, senses.Urgent);
}
