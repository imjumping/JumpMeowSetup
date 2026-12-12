using UnityEngine;
using UnityEngine.UI;
using System;

public class SliderForPages : MonoBehaviour, IPageListener
{
    private Slider slidor;
    private int maxpage = 6;
    public int TrackSpeed = 8;
    private int nowpage = 1;

    void Awake()
    {
        slidor = GetComponent<Slider>();
    }

    void OnEnable()
    {
        PageManager.OnConfigLoaded += InitFromConfig;
        if (PageManager.IsLoaded) InitFromConfig(); // 防漏事件
    }

    void OnDisable()
    {
        PageManager.OnConfigLoaded -= InitFromConfig;
    }

    private void InitFromConfig()
    {
        string s = PageManager.GetConfigValue("SetupMaxPages");
        if (int.TryParse(s, out int v) && v > 0)
            maxpage = v;
        else
            Debug.LogWarning($"[SliderForPages] SetupMaxPages 无效: \"{s}\"，沿用默认 {maxpage}");
    }

    public void OnPageChanged(int pagenow)
    {
        nowpage = pagenow;
        Debug.Log(pagenow);
    }

    void Update()
    {
        if (slidor == null) return;        
        slidor.maxValue = maxpage;
        slidor.value += (nowpage - slidor.value) * (1f - Mathf.Exp(-TrackSpeed * Time.deltaTime));
    }
}