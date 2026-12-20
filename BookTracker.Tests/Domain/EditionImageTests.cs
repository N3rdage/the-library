using BookTracker.Data;
using BookTracker.Data.Models;
using Xunit;

namespace BookTracker.Tests;

// Pure domain unit tests for Edition's image rules: no EF, no container.
[Trait("Category", TestCategories.Unit)]
public class EditionImageTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc);

    // An edition with one copy (id 5) and the given number of images, ids 1..n.
    private static Edition EditionWithImages(int count)
    {
        var copy = TestEditions.Copy();
        copy.Id = 5;
        var edition = TestEditions.Edition(copies: [copy]);
        for (var i = 1; i <= count; i++)
            edition.AddImage(EditionImageKind.Other, $"https://blob/{i}.jpg", null, null, Now).Id = i;
        return edition;
    }

    private static int[] IdsInOrder(Edition edition) =>
        [.. edition.Images.OrderBy(i => i.SortOrder).Select(i => i.Id)];

    [Fact]
    public void AddImage_storesTheValues_andGoesToTheEnd()
    {
        var edition = EditionWithImages(2);

        var image = edition.AddImage(EditionImageKind.Inscription, " https://blob/x.jpg ", "  Signed  ", 5, Now);

        Assert.Equal(EditionImageKind.Inscription, image.Kind);
        Assert.Equal("https://blob/x.jpg", image.Url);
        Assert.Equal("Signed", image.Caption);
        Assert.Equal(5, image.CopyId);
        Assert.Equal(Now, image.AddedAt);
        Assert.Equal(2, image.SortOrder);
    }

    [Fact]
    public void AddImage_blankCaption_isStoredAsNull()
    {
        var image = EditionWithImages(0).AddImage(EditionImageKind.Front, "https://blob/a.jpg", "   ", null, Now);

        Assert.Null(image.Caption);
        Assert.Equal(0, image.SortOrder);
    }

    [Fact]
    public void AddImage_captionAtTheLimit_isAccepted_andOverItThrows()
    {
        var edition = EditionWithImages(0);

        edition.AddImage(EditionImageKind.Front, "https://blob/a.jpg", new string('c', EditionImage.CaptionMaxLength), null, Now);

        Assert.Throws<DomainRuleException>(() => edition.AddImage(
            EditionImageKind.Front, "https://blob/b.jpg", new string('c', EditionImage.CaptionMaxLength + 1), null, Now));
        Assert.Single(edition.Images);
    }

    [Fact]
    public void AddImage_thirteenth_throws()
    {
        var edition = EditionWithImages(Edition.MaxImages);

        var ex = Assert.Throws<DomainRuleException>(() =>
            edition.AddImage(EditionImageKind.Back, "https://blob/13.jpg", null, null, Now));

        Assert.Contains("12", ex.Message);
        Assert.Equal(Edition.MaxImages, edition.Images.Count);
    }

    [Fact]
    public void AddImage_copyOfAnotherEdition_throws()
    {
        var edition = EditionWithImages(0);

        Assert.Throws<DomainRuleException>(() =>
            edition.AddImage(EditionImageKind.Front, "https://blob/a.jpg", null, 99, Now));
        Assert.Empty(edition.Images);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void AddImage_blankUrl_throws(string url)
    {
        Assert.Throws<DomainRuleException>(() =>
            EditionWithImages(0).AddImage(EditionImageKind.Front, url, null, null, Now));
    }

    [Fact]
    public void AddImage_undefinedKind_throws()
    {
        Assert.Throws<DomainRuleException>(() =>
            EditionWithImages(0).AddImage((EditionImageKind)42, "https://blob/a.jpg", null, null, Now));
    }

    [Fact]
    public void RemoveImage_returnsIt_andClosesTheGap()
    {
        var edition = EditionWithImages(3);

        var removed = edition.RemoveImage(2);

        Assert.Equal("https://blob/2.jpg", removed.Url);
        Assert.Equal([1, 3], IdsInOrder(edition));
        Assert.Equal([0, 1], edition.Images.OrderBy(i => i.SortOrder).Select(i => i.SortOrder));
    }

    [Fact]
    public void RemoveImage_unknownId_throws()
    {
        Assert.Throws<DomainRuleException>(() => EditionWithImages(1).RemoveImage(9));
    }

    [Fact]
    public void RelabelImage_setsKindCaptionAndCopy()
    {
        var edition = EditionWithImages(1);

        var image = edition.RelabelImage(1, EditionImageKind.Spine, "  Faded  ", 5);

        Assert.Equal(EditionImageKind.Spine, image.Kind);
        Assert.Equal("Faded", image.Caption);
        Assert.Equal(5, image.CopyId);
    }

    [Fact]
    public void RelabelImage_copyOfAnotherEdition_throws_andLeavesTheImage()
    {
        var edition = EditionWithImages(1);

        Assert.Throws<DomainRuleException>(() => edition.RelabelImage(1, EditionImageKind.Spine, "x", 99));

        var image = Assert.Single(edition.Images);
        Assert.Equal(EditionImageKind.Other, image.Kind);
        Assert.Null(image.CopyId);
    }

    [Fact]
    public void RelabelImage_captionTooLong_throws()
    {
        Assert.Throws<DomainRuleException>(() => EditionWithImages(1).RelabelImage(
            1, EditionImageKind.Front, new string('c', EditionImage.CaptionMaxLength + 1), null));
    }

    [Fact]
    public void ReorderImages_permutation_setsTheOrder()
    {
        var edition = EditionWithImages(3);

        edition.ReorderImages([3, 1, 2]);

        Assert.Equal([3, 1, 2], IdsInOrder(edition));
    }

    [Theory]
    [InlineData(new[] { 1, 2 })]
    [InlineData(new[] { 1, 2, 3, 4 })]
    [InlineData(new[] { 1, 1, 2 })]
    [InlineData(new[] { 1, 2, 9 })]
    public void ReorderImages_notAPermutation_throws_andKeepsTheOrder(int[] ids)
    {
        var edition = EditionWithImages(3);

        Assert.Throws<DomainRuleException>(() => edition.ReorderImages(ids));

        Assert.Equal([1, 2, 3], IdsInOrder(edition));
    }

    [Fact]
    public void RemoveCopy_clearsTheCopyOnItsImages()
    {
        var edition = EditionWithImages(0);
        var other = edition.AddCopy(BookCondition.Good, null, null, null);
        other.Id = 6;
        var ofRemoved = edition.AddImage(EditionImageKind.Inscription, "https://blob/a.jpg", null, 5, Now);
        var ofKept = edition.AddImage(EditionImageKind.Inscription, "https://blob/b.jpg", null, 6, Now);

        edition.RemoveCopy(5);

        Assert.Null(ofRemoved.CopyId);
        Assert.Equal(6, ofKept.CopyId);
    }

    // A second edition (id 20) with one copy (id 7) and images 101..100+count;
    // the first names copy 7.
    private static Edition OtherEditionWithImages(int count)
    {
        var copy = TestEditions.Copy(editionId: 20);
        copy.Id = 7;
        var edition = TestEditions.Edition(copies: [copy]);
        edition.Id = 20;
        for (var i = 1; i <= count; i++)
            edition.AddImage(EditionImageKind.Back, $"https://blob/o{i}.jpg", null, i == 1 ? 7 : null, Now).Id = 100 + i;
        return edition;
    }

    [Fact]
    public void AdoptImagesFrom_appendsTheOthersImagesInTheirOrder_andEmptiesTheOther()
    {
        var winner = EditionWithImages(2);
        winner.Id = 10;
        var loser = OtherEditionWithImages(3);
        loser.ReorderImages([103, 101, 102]);
        var moving = loser.Images.ToList();

        var moved = winner.AdoptImagesFrom(loser);

        Assert.Equal(3, moved);
        Assert.Empty(loser.Images);
        Assert.Equal([1, 2, 103, 101, 102], IdsInOrder(winner));
        Assert.Equal([0, 1, 2, 3, 4], winner.Images.OrderBy(i => i.SortOrder).Select(i => i.SortOrder));
        Assert.All(moving, i => Assert.Equal(10, i.EditionId));
        var first = moving.Single(i => i.Id == 101);
        Assert.Equal(7, first.CopyId);
        Assert.Equal("https://blob/o1.jpg", first.Url);
        Assert.Equal(Now, first.AddedAt);
    }

    [Fact]
    public void AdoptImagesFrom_upToTheLimit_isAccepted()
    {
        var winner = EditionWithImages(Edition.MaxImages - 4);
        var loser = OtherEditionWithImages(4);

        Assert.Equal(4, winner.AdoptImagesFrom(loser));
        Assert.Equal(Edition.MaxImages, winner.Images.Count);
    }

    [Fact]
    public void AdoptImagesFrom_overTheLimit_throws_andChangesNothing()
    {
        var winner = EditionWithImages(Edition.MaxImages - 3);
        winner.Id = 10;
        var loser = OtherEditionWithImages(4);

        var ex = Assert.Throws<DomainRuleException>(() => winner.AdoptImagesFrom(loser));

        Assert.Contains("13", ex.Message);
        Assert.Contains("12", ex.Message);
        Assert.Equal(Edition.MaxImages - 3, winner.Images.Count);
        Assert.Equal([101, 102, 103, 104], IdsInOrder(loser));
        Assert.All(loser.Images, i => Assert.Equal(0, i.EditionId));
    }
}
