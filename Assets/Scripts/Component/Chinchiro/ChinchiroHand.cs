using System;
using System.Collections.Generic;

public enum ChinchiroRole
{
    NoHand,
    Hifumi,
    Deme,
    Shigoro,
    Arashi,
    Pinzoro,
}

public enum ChinchiroOutcome
{
    Draw,
    NoHandDraw,
    DealerWin,
    ChildWin,
}

public readonly struct ChinchiroHand : IEquatable<ChinchiroHand>
{
    public ChinchiroRole Role { get; }
    public int Deme { get; }
    public int Multiplier { get; }
    public IReadOnlyList<int> Dice { get; }

    public bool IsResolved => Role != ChinchiroRole.NoHand;
    public bool IsDealerImmediate => Role is ChinchiroRole.Pinzoro or ChinchiroRole.Arashi or ChinchiroRole.Shigoro or ChinchiroRole.Hifumi;
    public bool IsDealerImmediateWin => Role is ChinchiroRole.Pinzoro or ChinchiroRole.Arashi or ChinchiroRole.Shigoro;

    public ChinchiroHand(ChinchiroRole role, int deme, int multiplier, IReadOnlyList<int> dice)
    {
        Role = role;
        Deme = deme;
        Multiplier = multiplier;
        Dice = dice;
    }

    public bool Equals(ChinchiroHand other)
    {
        return Role == other.Role && Deme == other.Deme && Multiplier == other.Multiplier;
    }

    public override bool Equals(object obj)
    {
        return obj is ChinchiroHand other && Equals(other);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine((int)Role, Deme, Multiplier);
    }
}

public static class ChinchiroHandEvaluator
{
    public static ChinchiroHand Evaluate(IReadOnlyList<int> dice)
    {
        if (dice == null || dice.Count != 3)
            throw new ArgumentException("Dice must contain exactly three values.", nameof(dice));

        var sorted = new[] { dice[0], dice[1], dice[2] };
        for (int i = 0; i < sorted.Length; i++)
        {
            if (sorted[i] is < 1 or > 6)
                throw new ArgumentOutOfRangeException(nameof(dice));
        }

        Array.Sort(sorted);

        if (sorted[0] == 1 && sorted[1] == 1 && sorted[2] == 1)
            return new ChinchiroHand(ChinchiroRole.Pinzoro, 0, 5, sorted);

        if (sorted[0] == sorted[2])
            return new ChinchiroHand(ChinchiroRole.Arashi, 0, 3, sorted);

        if (sorted[0] == 4 && sorted[1] == 5 && sorted[2] == 6)
            return new ChinchiroHand(ChinchiroRole.Shigoro, 0, 2, sorted);

        if (sorted[0] == 1 && sorted[1] == 2 && sorted[2] == 3)
            return new ChinchiroHand(ChinchiroRole.Hifumi, 0, 2, sorted);

        if (sorted[0] == sorted[1])
            return new ChinchiroHand(ChinchiroRole.Deme, sorted[2], 1, sorted);

        if (sorted[1] == sorted[2])
            return new ChinchiroHand(ChinchiroRole.Deme, sorted[0], 1, sorted);

        return new ChinchiroHand(ChinchiroRole.NoHand, 0, 1, sorted);
    }

    public static ChinchiroOutcome Compare(ChinchiroHand dealer, ChinchiroHand child)
    {
        if (dealer.Role == ChinchiroRole.Hifumi)
            return ChinchiroOutcome.ChildWin;
        if (child.Role == ChinchiroRole.Hifumi)
            return ChinchiroOutcome.DealerWin;
        if (dealer.Role == ChinchiroRole.NoHand && child.Role == ChinchiroRole.NoHand)
            return ChinchiroOutcome.NoHandDraw;

        int roleComparison = dealer.Role.CompareTo(child.Role);
        if (roleComparison > 0)
            return ChinchiroOutcome.DealerWin;
        if (roleComparison < 0)
            return ChinchiroOutcome.ChildWin;

        if (dealer.Role != ChinchiroRole.Deme)
            return ChinchiroOutcome.Draw;

        return dealer.Deme.CompareTo(child.Deme) switch
        {
            > 0 => ChinchiroOutcome.DealerWin,
            < 0 => ChinchiroOutcome.ChildWin,
            _ => ChinchiroOutcome.Draw,
        };
    }

    public static int GetPayoutMultiplier(ChinchiroHand dealer, ChinchiroHand child, ChinchiroOutcome outcome)
    {
        if (outcome == ChinchiroOutcome.Draw)
            return 1;
        if (outcome == ChinchiroOutcome.NoHandDraw)
            return 1;
        if (dealer.Role == ChinchiroRole.Hifumi)
            return dealer.Multiplier;
        if (child.Role == ChinchiroRole.Hifumi)
            return child.Multiplier;

        return outcome == ChinchiroOutcome.DealerWin ? dealer.Multiplier : child.Multiplier;
    }
}
