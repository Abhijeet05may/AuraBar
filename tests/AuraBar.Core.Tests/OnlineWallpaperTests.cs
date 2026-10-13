using System.Text;
using AuraBar.Core.Services;
using Xunit;

namespace AuraBar.Core.Tests;

public class OnlineWallpaperTests
{
    private static IReadOnlyList<OnlineWallpaper> Parse(string json) => OnlineWallpaperService.Parse(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void The_gallery_list_keeps_landscape_photos_large_enough_for_a_screen()
    {
        var photos = Parse("""
            [ {"id":"3","author":"Alejandro Escamilla","width":5000,"height":3333,"url":"https://unsplash.com/photos/x","download_url":"https://picsum.photos/id/3/5000/3333"},
              {"id":"7","author":"Tall One","width":3000,"height":4500},
              {"id":"8","author":"Small One","width":1200,"height":800},
              {"id":"9","width":2000,"height":1000},
              {"id":10,"author":"Wrong id type","width":4000,"height":3000},
              {"author":"No id","width":4000,"height":3000},
              "noise" ]
            """);

        Assert.Equal(["3", "9"], photos.Select(p => p.Id));
        Assert.Equal("Alejandro Escamilla", photos[0].Author);
        Assert.Equal((5000, 3333), (photos[0].Width, photos[0].Height));
        Assert.Equal("", photos[1].Author);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("")]
    public void Anything_that_is_not_the_list_gives_no_photos(string json) => Assert.Empty(Parse(json));

    [Fact]
    public void A_photo_is_asked_for_by_id_at_the_size_wanted() =>
        Assert.Equal("https://picsum.photos/id/237/1920/1080.jpg", new OnlineWallpaper("237", "x", 5000, 3000).Url(1920, 1080));
}
