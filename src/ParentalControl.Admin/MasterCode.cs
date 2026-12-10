namespace ParentalControl.Admin;

/// <summary>
/// Provides the baked-in master code.
/// The actual value lives in MasterCode.local.cs (gitignored).
/// When that file is absent (e.g. the GitHub Actions release build)
/// Value returns null and the admin panel opens without a gate.
/// </summary>
public static partial class MasterCode
{
    // Implemented in MasterCode.local.cs — omitting that file = no gate.
    static partial void GetValue(ref string? value);

    public static string? Value
    {
        get
        {
            string? v = null;
            GetValue(ref v);
            return v;
        }
    }
}
