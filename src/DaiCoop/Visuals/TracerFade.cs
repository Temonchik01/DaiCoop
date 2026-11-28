using System;
using UnityEngine;

namespace DaiCoop.Visuals;

public class TracerFade : MonoBehaviour
{
    public LineRenderer Line;
    public Light MuzzleLight;
    public float LifeTime = 0.14f;
    private float _timer;

    public TracerFade(IntPtr ptr) : base(ptr) { }

    private void Update()
    {
        _timer += Time.deltaTime;
        float t = Mathf.Clamp01(_timer / LifeTime);
        if (Line != null)
        {
            float w = Mathf.Lerp(0.045f, 0.002f, t);
            Line.startWidth = w;
            Line.endWidth = w * 0.5f;
        }
        if (MuzzleLight != null)
        {
            MuzzleLight.intensity = Mathf.Lerp(4f, 0f, t * 2f);
        }
        if (_timer >= LifeTime)
        {
            Destroy(gameObject);
        }
    }
}
