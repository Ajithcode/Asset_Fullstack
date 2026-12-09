namespace A360.Security;

public static class A360ClaimTypes
{
    public const string Subject = "sub";
    public const string UserId = "user_id";
    public const string UserName = "name";
    public const string Email = "email";
    public const string Role = "role";
    public const string RoleId = "role_id";
    public const string ClientId = "client_id";
    public const string TenantId = "tenant_id";

    /// <summary>Set only on service tokens (<see cref="ServiceTokenIssuer"/>): the calling service's name.</summary>
    public const string Service = "svc";
}
