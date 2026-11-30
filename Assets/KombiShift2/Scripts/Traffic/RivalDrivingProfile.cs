using System;
using UnityEngine;

namespace KombiShift2.Traffic
{
    public enum RivalPersonality { Conservative, Competitive, Aggressive }
    [Serializable]
    public sealed class RivalDrivingProfile
    {
        public RivalPersonality personality = RivalPersonality.Conservative;
        [Min(0f)] public float passengerValue = 8f, travelCost = .12f, congestionPenalty = 4f, reservationPenalty = 30f;
        [Min(1f)] public float reassessSeconds = 4f, switchAdvantage = 3f, followingSeconds = 2f;
        [Range(0f, 35f)] public float maxSteering = 32f;
        [Min(.1f)] public float acceleration = 2f, braking = 4f;
        public bool allowOvertaking;
        // Ruthless crews: run red lights, stop signs and give-way lines, ignore speed limits and overtake
        // anywhere (into the oncoming lane when it is clear). They still brake for anything directly ahead.
        public bool ignoresRules;
        public float speedMultiplier = 1f;
        // Head-to-head: extra value for the stop the player is heading to, and a burst of pace while racing for it.
        [Min(0f)] public float contestBonus;
        [Min(1f)] public float raceBoost = 1f;
        public static RivalDrivingProfile For(RivalPersonality kind) => new() {
            personality = kind,
            allowOvertaking = kind != RivalPersonality.Conservative,
            ignoresRules = kind == RivalPersonality.Aggressive,
            speedMultiplier = kind == RivalPersonality.Aggressive ? 1.75f : kind == RivalPersonality.Competitive ? 1.35f : .9f,
            followingSeconds = kind == RivalPersonality.Aggressive ? .45f : kind == RivalPersonality.Competitive ? .9f : 2f,
            maxSteering = kind == RivalPersonality.Conservative ? 32f : 35f,
            braking = kind == RivalPersonality.Conservative ? 4f : kind == RivalPersonality.Aggressive ? 7f : 5.5f,
            reassessSeconds = kind == RivalPersonality.Aggressive ? .75f : kind == RivalPersonality.Competitive ? 1.5f : 4f,
            switchAdvantage = kind == RivalPersonality.Aggressive ? 1f : kind == RivalPersonality.Competitive ? 2f : 3f,
            acceleration = kind == RivalPersonality.Aggressive ? 5.5f : kind == RivalPersonality.Competitive ? 3.4f : 2f,
            passengerValue = kind == RivalPersonality.Aggressive ? 18f : kind == RivalPersonality.Competitive ? 11f : 8f,
            contestBonus = kind == RivalPersonality.Aggressive ? 90f : kind == RivalPersonality.Competitive ? 20f : 0f,
            raceBoost = kind == RivalPersonality.Aggressive ? 1.35f : kind == RivalPersonality.Competitive ? 1.1f : 1f };
        // How far over a posted limit this driver will push (Harare kombi style).
        public float LimitTolerance => personality == RivalPersonality.Aggressive ? 1.3f : personality == RivalPersonality.Competitive ? 1.15f : 1f;
        public float Utility(int demand, int seats, float distance, float speed, int congestion, bool reserved)
            => Mathf.Min(demand, seats) * passengerValue - distance / Mathf.Max(1f, speed) * travelCost - congestion * congestionPenalty - (reserved ? reservationPenalty : 0f);
    }
}
