using System.Collections.Generic;

namespace WrldCity.Roads
{
    public sealed class RoadRoutePlan
    {
        private readonly List<RoadLane> lanes;
        private readonly List<RoadLaneConnection> movements;

        public IReadOnlyList<RoadLane> Lanes => lanes;
        public IReadOnlyList<RoadLaneConnection> Movements => movements;
        public bool IsReachable => lanes.Count > 0;
        public float TotalCost { get; }
        public string FailureReason { get; }

        internal RoadRoutePlan(List<RoadLane> routeLanes, List<RoadLaneConnection> routeMovements,
            float totalCost, string failureReason)
        {
            lanes = routeLanes ?? new List<RoadLane>();
            movements = routeMovements ?? new List<RoadLaneConnection>();
            TotalCost = totalCost;
            FailureReason = failureReason;
        }
    }
}
