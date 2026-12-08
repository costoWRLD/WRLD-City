using System;
using UnityEngine;

namespace WrldCity.Roads
{
    public enum RoadMovementConflictRule
    {
        Conflict,
        Compatible
    }

    [Serializable]
    public sealed class RoadMovementConflict
    {
        public RoadLaneConnection first;
        public RoadLaneConnection second;
        public RoadMovementConflictRule rule = RoadMovementConflictRule.Conflict;
        public Vector3 zoneCenter;
        [Min(0f)] public float clearance;
    }
}
