namespace Sangha.Core.Common;

/// <summary>
/// Who is acting, for which sangha, at which branch, with which permissions.
/// Built by the API from the token and the X-Branch-Id header on every request.
/// </summary>
public sealed record RequestContext(
    string SanghaCode,
    long UserId,
    short BranchId,
    string BranchCode,
    string Role,
    IReadOnlySet<string> Permissions)
{
    public bool Can(string permission)
    {
        if (Permissions.Contains("*") || Permissions.Contains(permission)) return true;
        var dot = permission.IndexOf('.');
        return dot > 0 && Permissions.Contains(permission[..dot] + ".*");
    }

    public void Require(string permission)
    {
        if (!Can(permission)) throw DomainException.Forbidden($"Your role ({Role}) does not allow '{permission}'");
    }
}
