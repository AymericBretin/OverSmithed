using System.Diagnostics;
using Object = UnityEngine.Object;

namespace OverSmithed.Core
{
    /// <summary>
    /// Info logs of the game rules (new order, shift countdown, furnace fire...). They only exist in the editor and in
    /// debug builds (DEBUG): in a release build the calls are removed by the compiler, even the text they would build,
    /// so a busy shift costs nothing. Warnings and errors keep using Debug.LogWarning / Debug.LogError.
    /// </summary>
    public static class GameLog
    {
        [Conditional("UNITY_EDITOR"), Conditional("DEBUG")]
        public static void Info(string message)
        {
            UnityEngine.Debug.Log(message);
        }

        [Conditional("UNITY_EDITOR"), Conditional("DEBUG")]
        public static void Info(string message, Object context)
        {
            UnityEngine.Debug.Log(message, context);
        }
    }
}
