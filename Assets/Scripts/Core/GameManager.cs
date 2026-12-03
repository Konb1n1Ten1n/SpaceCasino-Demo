using UnityEngine;

public abstract class GameManager<T> : MonoBehaviour where T : GameManager<T>
{
    static T m_Instance;
    static bool m_IsQuitting;

    public static T Instance
    {
        get
        {
            if (m_IsQuitting) return null;

            if (m_Instance == null)
            {
                m_Instance = FindAnyObjectByType<T>();
                if (m_Instance == null)
                {
#if UNITY_EDITOR
                    if (UnityEditor.EditorApplication.isPlaying) 
                        Debug.LogError(typeof(T).Name + "のインスタンスがシーン内に存在しません。");
#endif
                }
            }
            return m_Instance;
        }
    }

    protected virtual void Awake()
    {
        m_IsQuitting = false;

        if (m_Instance != null && m_Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        m_Instance = (T)this;
        DontDestroyOnLoad(gameObject);
    }

    protected virtual void OnApplicationQuit()
    {
        m_IsQuitting = true;
    }

    protected virtual void OnQuit() { }
}
