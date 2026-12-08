
using UnityEngine;
using StarterAssets;

public class VehicleEnterExit : MonoBehaviour
{
    [Header("References")]
    public CarController car;
    public Transform enterPoint;     // empty object just outside the driver door
    public Transform exitPoint;      // where the player stands after getting out
    public GameObject driveCamera;   // Cinemachine camera for driving

    [Header("Settings")]
    public float enterRange = 2.5f;
    public float maxExitSpeed = 2f;  // metres per second; you can't leave a moving car

    GameObject player;
    GameInput input;
    Rigidbody rb;

    void Awake()
    {
        input = new GameInput();
        if (car == null) car = GetComponent<CarController>();
        rb = GetComponent<Rigidbody>();
    }

    void OnEnable() { input.Player.Enable(); input.Vehicle.Enable(); }
    void OnDisable() { input.Player.Disable(); input.Vehicle.Disable(); }

    void Start()
    {
        var pc = FindFirstObjectByType<ThirdPersonController>();
        if (pc != null) player = pc.gameObject;
        if (driveCamera != null) driveCamera.SetActive(false);
    }

    void Update()
    {
        if (player == null) return;
        var state = GameManager.Instance.CurrentState;

        if (state == GameState.City)
        {
            float dist = Vector3.Distance(player.transform.position, enterPoint.position);
            if (dist <= enterRange && input.Player.Interact.WasPressedThisFrame())
                Enter();
        }
        else if (state == GameState.Driving && car.occupied)
        {
            if (input.Vehicle.Exit.WasPressedThisFrame()
                && rb.linearVelocity.magnitude <= maxExitSpeed)
                Exit();
        }
    }

    void Enter()
    {
        // Later: play the door-open animation here before hiding the player
        player.SetActive(false);
        car.occupied = true;
        if (driveCamera != null) driveCamera.SetActive(true);
        GameManager.Instance.ChangeState(GameState.Driving);
    }

    void Exit()
    {
        car.occupied = false;
        if (driveCamera != null) driveCamera.SetActive(false);

        player.transform.SetPositionAndRotation(exitPoint.position, exitPoint.rotation);
        player.SetActive(true);
        GameManager.Instance.ChangeState(GameState.City);
    }

    void OnDrawGizmosSelected()
    {
        if (enterPoint == null) return;
        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(enterPoint.position, enterRange);
    }
}