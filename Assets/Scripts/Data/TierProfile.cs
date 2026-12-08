using System;
using UnityEngine;

[Serializable]
public struct TierEntry
{
    public float speedMultiplier;
    public float torqueMultiplier;
}

[CreateAssetMenu(fileName = "TierProfile", menuName = "Game/Tier Profile")]
public class TierProfile : ScriptableObject
{
    // Index 0 = D, 1 = C, 2 = B, 3 = A
    public TierEntry[] entries = new TierEntry[]
    {
        new TierEntry { speedMultiplier = 1.00f, torqueMultiplier = 1.00f },
        new TierEntry { speedMultiplier = 1.10f, torqueMultiplier = 1.15f },
        new TierEntry { speedMultiplier = 1.20f, torqueMultiplier = 1.30f },
        new TierEntry { speedMultiplier = 1.35f, torqueMultiplier = 1.50f },
    };

    public TierEntry Get(Tier tier) => entries[(int)tier];
}