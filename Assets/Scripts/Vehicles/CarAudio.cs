using UnityEngine;

public class CarAudio : MonoBehaviour
{
    public CarController car;
    public AudioClip skidLoop;          // optional, shared by all cars

    [Header("Feel")]
    public float[] gearTops = { 0.18f, 0.35f, 0.55f, 0.78f, 1f };
    public float idleVolume = 0.3f;
    public float loadVolume = 0.9f;
    public float rpmSmoothing = 6f;
    public float skidThreshold = 0.5f;

    AudioSource engine, skid;
    float rpm;

    void Awake()
    {
        if (car == null) car = GetComponent<CarController>();
        engine = MakeSource();
        skid = MakeSource();
        skid.clip = skidLoop;
    }

    AudioSource MakeSource()
    {
        var s = gameObject.AddComponent<AudioSource>();
        s.loop = true;
        s.playOnAwake = false;
        s.spatialBlend = 0.7f;
        s.volume = 0f;
        return s;
    }

    void Start()
    {
        var d = car.definition;
        if (d != null && d.engineLoop != null)
        {
            engine.clip = d.engineLoop;
            engine.Play();
        }
        if (skid.clip != null) skid.Play();
    }

    void Update()
    {
        var d = car.definition;
        if (d == null || engine.clip == null) return;

        bool on = car.occupied;
        float f = Mathf.Clamp01(car.SpeedKmh / Mathf.Max(1f, car.TopSpeedKmh));

        // Fake gearbox: rpm climbs inside a gear, then drops at each shift
        int gear = 0;
        while (gear < gearTops.Length - 1 && f > gearTops[gear]) gear++;
        float lower = gear == 0 ? 0f : gearTops[gear - 1];
        float inGear = Mathf.InverseLerp(lower, gearTops[gear], f);

        float targetRpm = Mathf.Lerp(0.25f, 1f, inGear);
        targetRpm = Mathf.Max(targetRpm, car.ThrottleInput * 0.7f);   // revs up at a standstill
        if (!on) targetRpm = 0f;

        rpm = Mathf.Lerp(rpm, targetRpm, rpmSmoothing * Time.deltaTime);

        engine.pitch = Mathf.Lerp(d.idlePitch, d.maxPitch, rpm);
        float targetVol = on ? Mathf.Lerp(idleVolume, loadVolume, car.ThrottleInput) : 0f;
        engine.volume = Mathf.Lerp(engine.volume, targetVol, 8f * Time.deltaTime);

        // Tyre squeal when the tyres slide
        if (skid.clip != null)
        {
            float squeal = on && car.SpeedKmh > 8f
                ? Mathf.InverseLerp(skidThreshold, 1f, car.Slip) : 0f;
            skid.volume = Mathf.Lerp(skid.volume, squeal * 0.8f, 10f * Time.deltaTime);
            skid.pitch = Mathf.Lerp(0.9f, 1.2f, squeal);
        }
    }
}