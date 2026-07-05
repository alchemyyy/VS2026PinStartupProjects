using System;
using System.Threading;

namespace VS2026PinStartupProjects;

/// <summary>
/// Classifies exceptions that should not be swallowed by extension event handlers.
/// </summary>
internal static class ExceptionUtility
{
    /// <summary>
    /// Returns true when an exception indicates process state corruption or shutdown.
    /// </summary>
    public static bool IsFatal(Exception exception)
    {
        switch (exception)
        {
            case AppDomainUnloadedException:
            case BadImageFormatException:
            case CannotUnloadAppDomainException:
            case InvalidProgramException:
            case OutOfMemoryException:
            case ThreadAbortException:
                return true;
            default:
                return false;
        }
    }
}
