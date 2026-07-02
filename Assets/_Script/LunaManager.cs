using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Random = UnityEngine.Random;

public class LunaManager : MonoBehaviour
{
    public static LunaManager ins;
    [LunaPlaygroundField("Action To Store")]public int countActionFinal=5;
    public int countAction=0;
    [LunaPlaygroundField("Time Show EndGame")] public float timeEndCreative=30;
    [LunaPlaygroundField("Light Insensity")] public float lightInsensity=1.5f;
    [LunaPlaygroundField("Light Color")] public Color lightColor=Color.white;
    [LunaPlaygroundAsset("Music")] public AudioClip musicClip;
    [LunaPlaygroundField("Music Volume")] public float musicVolume;
    public AudioSource musicSource;
    public Light[] lights;
    public bool isCretiveEnd;
    public bool isCretivePause;
    private bool _isMusicReady;
    private bool _hasStartedMusic;
    private void Awake()
    {
        ins = this;
    }
    public Button[] lstBtnInstall;
    public GameObject EndCard;
    public GameObject WinCard;
    


    // Start is called before the first frame update
    void Start()
    {
        Luna.Unity.LifeCycle.OnPause += PauseGameplay;
        Luna.Unity.LifeCycle.OnResume += ResumeGameplay;
        foreach (var VARIABLE in lstBtnInstall)
        {
            VARIABLE.onClick.AddListener(OnClickEndCard);
        }
        EndCard.SetActive(false);
        WinCard.SetActive(false);
        
        for (int i = 0; i < lights.Length; i++)
        {
            lights[i].intensity = lightInsensity;
            lights[i].color = lightColor;
       }
       _isMusicReady = musicSource != null && musicClip != null;
       if (_isMusicReady)
       {
           musicSource.clip = musicClip;
           musicSource.volume = musicVolume;
       }
        Invoke(nameof(ShowEndCard),timeEndCreative);
    }

    private void Update()
    {
        if (_hasStartedMusic || !_isMusicReady)
        {
            return;
        }

        if (Input.GetMouseButtonDown(0) || Input.touchCount > 0)
        {
            StartMusicAfterUserGesture();
        }
    }

    private void StartMusicAfterUserGesture()
    {
        if (_hasStartedMusic || !_isMusicReady)
        {
            return;
        }

        musicSource.Play();
        _hasStartedMusic = true;
    }

    public void CheckClickShowEndCard(float time=0)
    {
        countAction++;
        if (countActionFinal > 0 && countAction >= countActionFinal)
        {
            ShowEndCardDelay(3);
        }
    }
    // Update is called once per frame
    public void PauseGameplay()
    {
        Debug.Log("Pause game");
        Time.timeScale = 0;
    }

    public void ResumeGameplay()
    {
        Debug.Log("Load game");
        Time.timeScale = 1;

        if (!_hasStartedMusic)
        {
            StartMusicAfterUserGesture();
        }
    }
    public void ShowEndCard()
    {
        if (!isCretiveEnd)
        {
            isCretiveEnd = true;
            ShowEndCardPanel();
            Debug.Log("Show end card");
            Luna.Unity.LifeCycle.GameEnded();
        }
    }
    public void ShowEndCardDelay(float time = 0)
    {
        if (!isCretiveEnd)
        {
            isCretiveEnd = true;
            Invoke(nameof(ShowEndCardPanel),time);
            Debug.Log("Show end card");
            Luna.Unity.LifeCycle.GameEnded();
        }
    }
    public void OnClickEndCard()
    {
        Debug.Log("Click end card");
        Luna.Unity.Playable.InstallFullGame();
    }
    public void ShowEndCardPanel()
    {
        EndCard.SetActive(true);
    }
    public void ShowWinCardPanel()
    {
        WinCard.SetActive(true);
    }
}
