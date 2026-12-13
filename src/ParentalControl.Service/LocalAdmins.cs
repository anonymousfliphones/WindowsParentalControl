using System.DirectoryServices.AccountManagement;

namespace ParentalControl.Service;

// Whether a user is a member of this PC's Administrators group (directly, like the Admin UI checks it).
public static class LocalAdmins
{
    private const string AdministratorsSid = "S-1-5-32-544";

    public static bool IsAdmin(string userSid)
    {
        try
        {
            using var context = new PrincipalContext(ContextType.Machine);
            using var group = GroupPrincipal.FindByIdentity(context, IdentityType.Sid, AdministratorsSid);
            if (group is null) return false;
            foreach (var member in group.GetMembers())
            {
                using (member)
                {
                    if (string.Equals(member.Sid?.Value, userSid, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
        }
        catch
        {
            // Can't tell: treat as not an admin.
        }
        return false;
    }
}
