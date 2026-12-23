using System;

namespace Glamfastic.Ipc;

/// <summary>Shared availability check: asks the other plugin for its API version every few seconds.</summary>
public abstract class IpcBase
{
    private DateTime lastCheck = DateTime.MinValue;
    private bool available;

    protected abstract bool CheckVersion();

    public bool Available
    {
        get
        {
            if (DateTime.UtcNow - lastCheck < TimeSpan.FromSeconds(3))
                return available;
            lastCheck = DateTime.UtcNow;
            try
            {
                available = CheckVersion();
            }
            catch
            {
                available = false;
            }

            return available;
        }
    }
}
