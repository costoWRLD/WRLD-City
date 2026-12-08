using UnityEngine;
using StarterAssets;

public class PlayerStateGate : MonoBehaviour
{
    ThirdPersonController controller;

    void Awake()
    {
        controller = GetComponent<ThirdPersonController>();
    }

    void Start()
    {
        GameManager.Instance.OnStateChanged += HandleStateChanged;
        Apply(GameManager.Instance.CurrentState);
    }

    void OnDestroy()
    {
        if (GameManager.Instance != null)
            GameManager.Instance.OnStateChanged -= HandleStateChanged;
    }

    void HandleStateChanged(GameState oldState, GameState newState) => Apply(newState);

    void Apply(GameState state)
    {
        // The character can only walk in the City state
        controller.enabled = (state == GameState.City);
    }
}