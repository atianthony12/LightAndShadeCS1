// Put on an object in the player's scene by AllocHookBuild: runs AllocHookTest at the player's start.
using UnityEngine;

public class AllocHookRunner : MonoBehaviour
{
    private void Start()
    {
        AllocHookTest.Run();
    }
}
