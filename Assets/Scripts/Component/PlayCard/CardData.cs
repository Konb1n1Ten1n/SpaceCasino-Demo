using UnityEngine;

public enum Suit
{
    Spade,
    Heart,
    Diamond,
    Club,
    Joker,
}

public enum Rank
{
    Joker = 0,
    Ace = 1,
    Two = 2,
    Three = 3,
    Four = 4,
    Five = 5,
    Six = 6,
    Seven = 7,
    Eight = 8,
    Nine = 9,
    Ten = 10,
    Jack = 11,
    Queen = 12,
    King = 13,
}

public class CardData : MonoBehaviour
{
    public Suit suit;
    public Rank rank;

    /// <summary>
    /// GameObject名（例：Card_Spade_Ace）からスート・ランクを解析して CardData を取得または作成します。
    /// </summary>
    public static CardData GetOrCreate(GameObject go)
    {
        var data = go.GetComponent<CardData>();
        if (data == null)
        {
            data = go.AddComponent<CardData>();
            ParseCardName(go.name, out data.suit, out data.rank);
        }
        return data;
    }

    /// <summary>
    /// "Card_Spade_Ace" のような名前からスート・ランクをパースします。
    /// </summary>
    static void ParseCardName(string name, out Suit suit, out Rank rank)
    {
        suit = Suit.Spade;
        rank = Rank.Ace;

        var parts = name.Split('_');
        if (parts.Length < 3) return;

        // スート解析
        switch (parts[1].ToLower())
        {
            case "spade": suit = Suit.Spade; break;
            case "heart": suit = Suit.Heart; break;
            case "diamond": suit = Suit.Diamond; break;
            case "club": suit = Suit.Club; break;
            case "joker": suit = Suit.Joker; rank = Rank.Joker; return;
        }

        // ランク解析
        switch (parts[2].ToLower())
        {
            case "ace": case "a": rank = Rank.Ace; break;
            case "two": case "2": case "02": rank = Rank.Two; break;
            case "three": case "3": case "03": rank = Rank.Three; break;
            case "four": case "4": case "04": rank = Rank.Four; break;
            case "five": case "5": case "05": rank = Rank.Five; break;
            case "six": case "6": case "06": rank = Rank.Six; break;
            case "seven": case "7": case "07": rank = Rank.Seven; break;
            case "eight": case "8": case "08": rank = Rank.Eight; break;
            case "nine": case "9": case "09": rank = Rank.Nine; break;
            case "ten": case "10": rank = Rank.Ten; break;
            case "jack": case "j": case "11": rank = Rank.Jack; break;
            case "queen": case "q": case "12": rank = Rank.Queen; break;
            case "king": case "k": case "13": rank = Rank.King; break;
        }
    }
}
