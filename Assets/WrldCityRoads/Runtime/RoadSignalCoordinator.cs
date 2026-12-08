using UnityEngine;

namespace WrldCity.Roads
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RoadNetwork))]
    public sealed class RoadSignalCoordinator : MonoBehaviour
    {
        [SerializeField] private float startOffsetSeconds;

        public float ElapsedTime => Time.time + startOffsetSeconds;
    }
}
