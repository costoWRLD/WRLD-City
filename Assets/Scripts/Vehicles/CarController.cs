using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public class CarController : MonoBehaviour
{
    [Header("Definition")]
    public CarDefinition definition;
    public TierProfile tierProfile;
    public Tier tier;

    [Header("Wheel colliders")]
    public WheelCollider frontLeft;
    public WheelCollider frontRight;
    public WheelCollider rearLeft;
    public WheelCollider rearRight;

    [Header("Wheel meshes")]
    public Transform frontLeftMesh;
    public Transform frontRightMesh;
    public Transform rearLeftMesh;
    public Transform rearRightMesh;

    [Header("Stability")]
    public Transform centerOfMass;

    [HideInInspector] public bool occupied;

    Rigidbody rb;
    GameInput input;
    WheelCollider[] wheels;
    float steer;

    public float SpeedKmh { get; private set; }
    public float TopSpeedKmh { get; private set; }
    public float ThrottleInput { get; private set; }
    public float Slip { get; private set; }

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        input = new GameInput();
        wheels = new[] { frontLeft, frontRight, rearLeft, rearRight };
        if (centerOfMass != null) rb.centerOfMass = centerOfMass.localPosition;
        ApplyDefinition();
        if (definition != null) tier = definition.baseTier;
    }

    void OnEnable() => input.Vehicle.Enable();
    void OnDisable() => input.Vehicle.Disable();

    public void SetTier(Tier newTier) => tier = newTier;

    // Copies the numbers from the definition onto the physics components
    void ApplyDefinition()
    {
        if (definition == null) return;

        rb.mass = definition.mass;

        foreach (var w in wheels)
        {
            w.suspensionDistance = definition.suspensionDistance;

            JointSpring s = w.suspensionSpring;
            s.spring = definition.spring;
            s.damper = definition.damper;
            w.suspensionSpring = s;

            WheelFrictionCurve fwd = w.forwardFriction;
            fwd.stiffness = definition.forwardGrip;
            w.forwardFriction = fwd;

            WheelFrictionCurve side = w.sidewaysFriction;
            side.stiffness = definition.sidewaysGrip;
            w.sidewaysFriction = side;
        }
    }

    void FixedUpdate()
    {
        if (definition == null) return;
        var d = definition;

#if UNITY_EDITOR
        ApplyDefinition();
#endif

        // Tier-adjusted numbers
        float speedMul = 1f, torqueMul = 1f;
        if (tierProfile != null)
        {
            TierEntry t = tierProfile.Get(tier);
            speedMul = t.speedMultiplier;
            torqueMul = t.torqueMultiplier;
        }
        float topSpeed = d.topSpeedKmh * speedMul;
        float torque = d.motorTorque * torqueMul;

        bool driving = occupied && GameManager.Instance.CurrentState == GameState.Driving;
        float throttle = driving ? input.Vehicle.Throttle.ReadValue<float>() : 0f;
        float brakeInput = driving ? input.Vehicle.Brake.ReadValue<float>() : 0f;
        float steerInput = driving ? input.Vehicle.Steer.ReadValue<float>() : 0f;
        bool handbrake = driving && input.Vehicle.Handbrake.IsPressed();

        float speed = rb.linearVelocity.magnitude * 3.6f;
        float forwardSpeed = Vector3.Dot(rb.linearVelocity, transform.forward) * 3.6f;
        SpeedKmh = speed;
        TopSpeedKmh = topSpeed;
        ThrottleInput = throttle;

        float slip = 0f;
        foreach(var w in wheels)
            if(w.GetGroundHit(out WheelHit hit))
                slip = Mathf.Max(slip, Mathf.Abs(hit.sidewaysSlip),Mathf.Abs(hit.forwardSlip));
        
        Slip = slip;

        float steerLimit = Mathf.Lerp(d.maxSteerAngle, d.highSpeedSteerAngle, speed / topSpeed);
        steer = Mathf.MoveTowards(steer, steerInput, d.steerResponse * Time.fixedDeltaTime);
        frontLeft.steerAngle = steer * steerLimit;
        frontRight.steerAngle = steer * steerLimit;

        float motor = 0f;
        float brake = 0f;

        if (!driving)
        {
            brake = d.brakeTorque;
        }
        else
        {
            if (throttle > 0.05f && forwardSpeed < topSpeed)
                motor = throttle * torque;

            if (throttle > 0.05f && forwardSpeed < -1f)
                brake = d.brakeTorque;

            if (brakeInput > 0.05f)
            {
                if (forwardSpeed > 1f)
                    brake = brakeInput * d.brakeTorque;
                else if (forwardSpeed > -d.reverseSpeedKmh)
                    motor = -brakeInput * torque * 0.5f;
            }

            if (throttle < 0.05f && brakeInput < 0.05f)
                brake = 150f;
        }

        foreach (var w in wheels)
        {
            w.motorTorque = motor;
            w.brakeTorque = brake;
        }

        if (handbrake)
        {
            rearLeft.brakeTorque = d.handbrakeTorque;
            rearRight.brakeTorque = d.handbrakeTorque;
        }

        rb.AddForce(-transform.up * d.downforce * rb.linearVelocity.magnitude);
    }
    void Update()
    {
        UpdateWheel(frontLeft, frontLeftMesh);
        UpdateWheel(frontRight, frontRightMesh);
        UpdateWheel(rearLeft, rearLeftMesh);
        UpdateWheel(rearRight, rearRightMesh);
    }

    void UpdateWheel(WheelCollider col, Transform mesh)
    {
        if (mesh == null) return;
        col.GetWorldPose(out Vector3 pos, out Quaternion rot);
        mesh.SetPositionAndRotation(pos, rot);
    }
}