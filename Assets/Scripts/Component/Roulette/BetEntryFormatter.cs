using System;

[Serializable]
public abstract class BetEntryFormatter
{
    public abstract string Format(BettingDividend role, int chipCount);
    public virtual string FormatName(BettingDividend role) => role.ToString().TrimStart('_');
    public virtual string FormatAmount(int chipCount) => chipCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary> 蟾ｦ: LowNum / 蜿ｳ: 1,000 </summary>
[Serializable]
public class NumberAmountFormatter : BetEntryFormatter
{
    public override string Format(BettingDividend role, int chipCount)
        => $"{FormatName(role)}   {FormatAmount(chipCount)}";
}
