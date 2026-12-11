using Microsoft.Data.SqlClient;

namespace BookTracker.Tests.Data;

/// <summary>
/// Guards against the deploy failure "Cannot find an authentication provider for
/// 'ActiveDirectoryDefault'": SqlClient 7 ships Entra ID authentication in the separate
/// Microsoft.Data.SqlClient.Extensions.Azure package, which BookTracker.Data must reference
/// for the Azure connection strings (Authentication=Active Directory Default) to open.
/// No database connection is made.
/// </summary>
public class SqlClientAuthenticationTests
{
    [Theory]
    [Trait("Category", TestCategories.Unit)]
    [InlineData(SqlAuthenticationMethod.ActiveDirectoryDefault)]
    [InlineData(SqlAuthenticationMethod.ActiveDirectoryManagedIdentity)]
    public void Entra_authentication_provider_is_available(SqlAuthenticationMethod method)
    {
        Assert.NotNull(SqlAuthenticationProvider.GetProvider(method));
    }
}
