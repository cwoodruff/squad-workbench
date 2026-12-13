using Microsoft.Extensions.Logging;

namespace Workbench.Core.Diagnostics;

/// <summary>
/// The minimum level the file log writes, changeable while the app runs. It is an instance, not
/// static, so each host and test owns its own. WB-027 binds WorkbenchSettings.LogLevel (WB-020) to
/// it, and the settings screen changes that setting.
/// </summary>
internal sealed class LogLevelSwitch
{
    /// <summary>The level used when nothing else is set (the WB-020 settings default).</summary>
    public const LogLevel DefaultLevel = LogLevel.Information;

    private volatile int _minimumLevel;

    public LogLevelSwitch(LogLevel minimumLevel = DefaultLevel)
    {
        MinimumLevel = minimumLevel;
    }

    /// <summary>The lowest level written. <see cref="LogLevel.None"/> writes nothing.</summary>
    public LogLevel MinimumLevel
    {
        get => (LogLevel)_minimumLevel;
        set
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Not a log level.");
            }

            _minimumLevel = (int)value;
        }
    }

    /// <summary>True when an entry at <paramref name="level"/> is written.</summary>
    public bool IsEnabled(LogLevel level) => level != LogLevel.None && level >= MinimumLevel;
}
