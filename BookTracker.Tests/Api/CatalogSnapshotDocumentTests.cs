using BookTracker.Web.Api.Documented;
using SharedCatalog = BookTracker.Shared.Catalog;

namespace BookTracker.Tests.Api;

[Trait("Category", TestCategories.Unit)]
public class CatalogSnapshotDocumentTests
{
    [Theory]
    [InlineData(typeof(CatalogSnapshot), typeof(SharedCatalog.CatalogSnapshot))]
    [InlineData(typeof(BookSnapshot), typeof(SharedCatalog.BookSnapshot))]
    [InlineData(typeof(EditionSnapshot), typeof(SharedCatalog.EditionSnapshot))]
    [InlineData(typeof(WorkSnapshot), typeof(SharedCatalog.WorkSnapshot))]
    [InlineData(typeof(AuthorContribution), typeof(SharedCatalog.AuthorContribution))]
    [InlineData(typeof(AuthorSnapshot), typeof(SharedCatalog.AuthorSnapshot))]
    [InlineData(typeof(SeriesSnapshot), typeof(SharedCatalog.SeriesSnapshot))]
    public void Mirror_hasTheSameMembersAsTheSharedRecord(Type mirror, Type shared)
    {
        Assert.Equal(Members(shared), Members(mirror));
    }

    private static string[] Members(Type type) => type.GetProperties()
        .Where(p => p.Name != "EqualityContract")
        .Select(p => $"{p.Name}:{Describe(p.PropertyType)}")
        .Order()
        .ToArray();

    // The mirror differs by namespace only, so compare by simple type name.
    private static string Describe(Type type) =>
        type.IsGenericType
            ? $"{type.Name}<{string.Join(",", type.GetGenericArguments().Select(Describe))}>"
            : type.Name;
}
