using UnityEngine;

[RequireComponent(typeof(CharacterController))]
public class PlayerController : MonoBehaviour
{
    public float walkSpeed = 3.5f;
    public float runSpeed = 6f;
    public float turnSmoothTime = 0.1f;
    public float gravity = -20f;

    CharacterController controller;
    GameInput input;
    float verticalVelocity;
    float turnVelocity;

    void Awake()
    {
        controller = GetComponent<CharacterController>();
        input = new GameInput();
    }

    void OnEnable() => input.Player.Enable();
    void OnDisable() => input.Player.Disable();

    void Update()
    {
        if (GameManager.Instance.CurrentState != GameState.City) return;

        Vector2 move2D = input.Player.Move.ReadValue<Vector2>();
        Vector3 dir = new Vector3(move2D.x, 0f, move2D.y);

        Vector3 move = Vector3.zero;
        if (dir.magnitude > 0.1f)
        {
            float targetAngle = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg
                                + Camera.main.transform.eulerAngles.y;
            float angle = Mathf.SmoothDampAngle(transform.eulerAngles.y, targetAngle,
                                                ref turnVelocity, turnSmoothTime);
            transform.rotation = Quaternion.Euler(0f, angle, 0f);
            move = Quaternion.Euler(0f, targetAngle, 0f) * Vector3.forward * dir.magnitude;
        }

        float speed = input.Player.Sprint.IsPressed() ? runSpeed : walkSpeed;

        if (controller.isGrounded && verticalVelocity < 0f) verticalVelocity = -2f;
        verticalVelocity += gravity * Time.deltaTime;

        controller.Move((move * speed + Vector3.up * verticalVelocity) * Time.deltaTime);
    }
}