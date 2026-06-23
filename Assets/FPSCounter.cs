using UnityEngine;

/// <summary>
/// Runtime FPS Counter - Sahneye herhangi bir GameObject'e ekle.
/// Inspector'dan renk, konum ve güncelleme aralığını ayarlayabilirsin.
/// </summary>
public class FPSCounter : MonoBehaviour
{
    [Header("Görüntüleme Ayarları")]
    [Tooltip("FPS sayacının ekrandaki yatay konumu (sol kenardan piksel)")]
    public int posX = 10;

    [Tooltip("FPS sayacının ekrandaki dikey konumu (üst kenardan piksel)")]
    public int posY = 10;

    [Tooltip("Yazı boyutu (piksel)")]
    public int fontSize = 20;

    [Header("Güncelleme Aralığı")]
    [Tooltip("FPS değerinin kaç saniyede bir hesaplanacağı")]
    public float updateInterval = 0.5f;

    [Header("Renk Eşikleri")]
    [Tooltip("Bu değerin üzerinde yeşil gösterilir")]
    public int goodFPS = 60;

    [Tooltip("Bu değerin altında kırmızı, arasında sarı gösterilir")]
    public int badFPS = 30;

    // --- Özel değişkenler ---
    private float _accum   = 0f;   // Aralık boyunca biriken süre
    private int   _frames  = 0;    // Aralık boyunca sayılan kare sayısı
    private float _timeleft;       // Sonraki güncellemeye kalan süre
    private float _currentFPS = 0f;

    private GUIStyle _style;
    private Rect     _rect;

    void Start()
    {
        _timeleft = updateInterval;

        _style = new GUIStyle
        {
            alignment = TextAnchor.UpperLeft,
            fontStyle  = FontStyle.Bold
        };
        _style.fontSize = fontSize;

        // Arka plan için yarı saydam siyah kutu çizilecek; boyut fontSize'a göre dinamik
        _rect = new Rect(posX, posY, fontSize * 6, fontSize + 10);
    }

    void Update()
    {
        _timeleft -= Time.unscaledDeltaTime;
        _accum    += Time.unscaledDeltaTime;
        _frames++;

        if (_timeleft <= 0f)
        {
            _currentFPS = _frames / _accum;
            _timeleft   = updateInterval;
            _accum      = 0f;
            _frames     = 0;
        }
    }

    void OnGUI()
    {
        // Arka plan: yarı saydam siyah panel
        GUI.color = new Color(0f, 0f, 0f, 0.55f);
        GUI.DrawTexture(_rect, Texture2D.whiteTexture);
        GUI.color = Color.white;

        // FPS değerine göre yazı rengi
        if (_currentFPS >= goodFPS)
            _style.normal.textColor = new Color(0.2f, 1f, 0.3f); // Yeşil
        else if (_currentFPS >= badFPS)
            _style.normal.textColor = new Color(1f, 0.85f, 0f);  // Sarı
        else
            _style.normal.textColor = new Color(1f, 0.25f, 0.2f); // Kırmızı

        string label = $"FPS: {Mathf.RoundToInt(_currentFPS)}";
        GUI.Label(_rect, "  " + label, _style);
    }
}