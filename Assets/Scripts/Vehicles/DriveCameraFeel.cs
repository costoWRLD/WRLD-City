using UnityEngine;
using Unity.Cinemachine;
[RequireComponent(typeof(CinemachineCamera))]

public class DriveCameraFeel : MonoBehaviour
{
    public CarController car;
    public float baseFov = 55f;
    public float maxFov = 70f;
    public float fovSmoothing = 4f;
    CinemachineCamera cam;

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Awake()
    {
        cam = GetComponent<CinemachineCamera>();
    }

    // Update is called once per frame
    void Update()
    {
        if(car == null) return;
        float f = Mathf.Clamp01(car.SpeedKmh / Mathf.Max(1f, car.TopSpeedKmh));
        float target = Mathf.Lerp(baseFov, maxFov, f * f);
        Debug.Log(target + " " + car.SpeedKmh);
        var lens = cam.Lens;
        lens.FieldOfView = Mathf.Lerp(lens.FieldOfView, target, fovSmoothing * Time.deltaTime);
    }
}
