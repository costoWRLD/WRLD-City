using System;
using UnityEngine;

public enum GameState { Boot, Intro, City, Driving, Dealership, Job }

public class GameManager : MonoBehaviour
{
    public static GameManager Instance { get; private set; }

    public GameState CurrentState { get; private set; } = GameState.Boot;

    // Other scripts can listen to this: (oldState, newState)
    public event Action<GameState, GameState> OnStateChanged;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    void Start()
    {
        ChangeState(GameState.City);
    }

    public void ChangeState(GameState next)
    {
        if (next == CurrentState) return;

        GameState old = CurrentState;
        CurrentState = next;

        Debug.Log($"State: {old} -> {next}");
        OnStateChanged?.Invoke(old, next);
    }

    [ContextMenu("Test: Driving")]
    void TestDriving() => ChangeState(GameState.Driving);

    [ContextMenu("Test: City")]
    void TestCity() => ChangeState(GameState.City);
}