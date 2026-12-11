namespace ParentalControl.Core.Security;

/// <summary>
/// The baked-in master code. The value lives in MasterCode.local.cs (gitignored);
/// without that file Value is null and no master code exists.
/// </summary>
public static partial class MasterCode
{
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
