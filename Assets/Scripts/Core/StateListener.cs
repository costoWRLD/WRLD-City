using UnityEngine;

public class StateListener : MonoBehaviour
{
    void Start()
    {
        GameManager.Instance.OnStateChanged += HandleStateChanged;
        Debug.Log($"Listener ready. Current state: {GameManager.Instance.CurrentState}");
    }

    void OnDestroy()
    {
        if (GameManager.Instance != null)
            GameManager.Instance.OnStateChanged -= HandleStateChanged;
    }

    void HandleStateChanged(GameState oldState, GameState newState)
    {
        Debug.Log($"Listener heard: {oldState} -> {newState}");
    }
}