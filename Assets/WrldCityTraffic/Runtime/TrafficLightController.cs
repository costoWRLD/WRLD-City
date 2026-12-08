using UnityEngine;

namespace WrldCity.Traffic
{
    public enum TrafficSignalState { Green, Yellow, Red }

    [DisallowMultipleComponent]
    public sealed class TrafficLightController : MonoBehaviour
    {
        [Min(0.1f)] public float greenSeconds = 12f;
        [Min(0.1f)] public float yellowSeconds = 2f;
        [Min(0.1f)] public float redSeconds = 10f;
        public TrafficSignalState startingState = TrafficSignalState.Green;

        public TrafficSignalState State { get; private set; }
        private float stateTimer;
        private bool externallyControlled;

        private void OnEnable()
        {
            State = startingState;
            stateTimer = DurationFor(State);
        }

        private void Update()
        {
            if (externallyControlled) return;
            stateTimer -= Time.deltaTime;
            if (stateTimer > 0f) return;

            State = State switch
            {
                TrafficSignalState.Green => TrafficSignalState.Yellow,
                TrafficSignalState.Yellow => TrafficSignalState.Red,
                _ => TrafficSignalState.Green
            };
            stateTimer = DurationFor(State);
        }

        private float DurationFor(TrafficSignalState state) => state switch
        {
            TrafficSignalState.Green => greenSeconds,
            TrafficSignalState.Yellow => yellowSeconds,
            _ => redSeconds
        };

        public bool RequiresStop => State != TrafficSignalState.Green;

        public void SetExternallyControlledState(TrafficSignalState value)
        {
            externallyControlled = true;
            State = value;
        }

        public void UseTimedCycle()
        {
            externallyControlled = false;
            State = startingState;
            stateTimer = DurationFor(State);
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = State switch
            {
                TrafficSignalState.Green => Color.green,
                TrafficSignalState.Yellow => Color.yellow,
                _ => Color.red
            };
            Gizmos.DrawWireSphere(transform.position, 0.7f);
        }
    }
}
