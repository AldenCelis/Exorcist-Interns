using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Fades the screen to black, runs actions while it is black (for example moving the player to
// another area, or switching cameras), then fades back in. Builds its own overlay the first time it
// is used, so there is nothing to set up in the scene. Several requests made around the same time
// share one fade: their actions all run in the same black moment, in the order they were asked for.
public class ScreenFader : MonoBehaviour
{
    private static ScreenFader instance;
    private Image overlay;
    private Coroutine running;
    private bool blackReached;
    private readonly List<Action> pending = new List<Action>();

    public static bool Busy => instance != null && instance.running != null;

    public static void Transition(Action atBlack, float fadeOut = 0.3f, float hold = 0.15f, float fadeIn = 0.6f)
    {
        if (instance == null)
        {
            var go = new GameObject("ScreenFader");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<ScreenFader>();
            instance.Build();
        }
        instance.pending.Add(atBlack);
        if (instance.running != null && !instance.blackReached) return;   // still fading out: join that fade
        if (instance.running != null) instance.StopCoroutine(instance.running);
        instance.blackReached = false;
        instance.running = instance.StartCoroutine(instance.Run(fadeOut, hold, fadeIn));
    }

    private void Build()
    {
        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1000;
        var imgObj = new GameObject("Black", typeof(RectTransform), typeof(Image));
        imgObj.transform.SetParent(transform, false);
        var rt = (RectTransform)imgObj.transform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
        overlay = imgObj.GetComponent<Image>();
        overlay.color = new Color(0, 0, 0, 0);
        overlay.raycastTarget = false;
    }

    private IEnumerator Run(float fadeOut, float hold, float fadeIn)
    {
        yield return Fade(overlay.color.a, 1f, fadeOut);
        blackReached = true;
        var actions = pending.ToArray();
        pending.Clear();
        foreach (var a in actions) a?.Invoke();
        yield return new WaitForSecondsRealtime(hold);
        yield return Fade(1f, 0f, fadeIn);
        blackReached = false;
        running = null;
    }

    private IEnumerator Fade(float from, float to, float seconds)
    {
        for (float t = 0; t < seconds; t += Time.unscaledDeltaTime)
        {
            SetAlpha(Mathf.Lerp(from, to, t / seconds));
            yield return null;
        }
        SetAlpha(to);
    }

    private void SetAlpha(float a)
    {
        var c = overlay.color; c.a = a; overlay.color = c;
    }
}
