using UnityEngine;

/// <summary>
/// Singleton which inherits MonoBehavior with initialization method
/// </summary>
public class SingletonMonoBehavior<T> : MonoBehaviorWithInit where T : MonoBehaviorWithInit
{
    // instance
    private static T _instance = null;

    // getter
    public static T Instance
    {
        get
        {
            if (!_instance)
            {
                // find instance out from the scene
                _instance = (T)FindObjectOfType(typeof(T));

                // not exist -> error
                if (!_instance)
                {
                    Debug.LogError(typeof(T) + " is nothing.");
                }
                // exists -> init
                else
                {
                    _instance.InitIfNeeded();
                }
            }

            return _instance;
        }
    }

    // initializer
    protected sealed override void Awake()
    {
        if (this == Instance)
        {
            return;
        }

        Debug.LogError(typeof(T) + " is duplicated.");
    }

    // check exits
    public static bool CheckExists()
    {
        if (!_instance)
        {
            // find instance out from the scene
            _instance = (T)FindObjectOfType(typeof(T));

            // not exist -> error
            if (!_instance)
            {
                Debug.LogError(typeof(T) + " is nothing.");
            }
            // exists -> init
            else
            {
                _instance.InitIfNeeded();
            }
        }

        return _instance != null;
    }

    // kill
    protected virtual void OnDestroy()
    {
        if (_instance == this)
        {
            _instance = null;
        }
    }
}


/// <summary>
/// MonoBehavior which has an initialization method
/// </summary>
public class MonoBehaviorWithInit : MonoBehaviour
{
    private bool _isInitialized = false;

    // initialize if necessary
    public void InitIfNeeded()
    {
        if (_isInitialized)
        {
            return;
        }

        Init();
        _isInitialized = true;
    }

    // initializer
    protected virtual void Init() {}

    protected virtual void Awake() {}
}