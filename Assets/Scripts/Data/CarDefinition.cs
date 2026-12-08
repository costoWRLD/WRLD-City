using UnityEngine;
using UnityEngine.Serialization;

[CreateAssetMenu(fileName = "NewCar", menuName = "Game/Car Definition")]
public class CarDefinition : ScriptableObject
{
    [Header("Identity (the chain will refer to carId later)")]
    public int carId;
    public string displayName = "New Car";
    public int price = 0;
    public GameObject prefab;

    [Header("What it is (fixed for this model)")]
    public BodyType bodyType = BodyType.Van;
    public bool raceEligible = true;      // lorries, trucks and minibuses: off
    public bool premiumSeating = false;   // unlocks VIP fare jobs (muscle, supercar)

    [Header("How good it is (can be promoted by upgrades)")]
    [FormerlySerializedAs("carClass")]
    public Tier baseTier = Tier.D;        // the tier this car is sold at
    public Tier maxTier = Tier.B;         // the highest an upgrade can reach

    [Header("Body")]
    public float mass = 1300f;

    [Header("Engine and brakes (tier D values; tiers multiply these)")]
    public float motorTorque = 1200f;
    public float brakeTorque = 3500f;
    public float handbrakeTorque = 6000f;
    public float topSpeedKmh = 140f;
    public float reverseSpeedKmh = 30f;

    [Header("Steering")]
    public float maxSteerAngle = 32f;
    public float highSpeedSteerAngle = 8f;
    public float steerResponse = 5f;

    [Header("Grip")]
    [Range(0.5f, 3f)] public float forwardGrip = 1.5f;
    [Range(0.5f, 3f)] public float sidewaysGrip = 1.5f;



    [Header("Suspension")]
    public float suspensionDistance = 0.2f;
    public float spring = 35000f;
    public float damper = 4500f;

    [Header("Stability")]
    public float downforce = 30f;

    [Header("Audio")]
    public AudioClip engineLoop;
    public float idlePitch = 0.8f;
    public float maxPitch = 2.0f;
}