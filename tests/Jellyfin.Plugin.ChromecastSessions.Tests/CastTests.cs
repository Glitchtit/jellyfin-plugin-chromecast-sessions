using System.Net;
using System.Security.Claims;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Dto;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using User = Jellyfin.Database.Implementations.Entities.User;

namespace Jellyfin.Plugin.ChromecastSessions.Tests;

public class CastTests
{
    private const string Chromecast = "Mozilla/5.0 (X11; Linux armv7l) Chrome/90.0 Safari/537.36 CrKey/1.56.500000";
    private static readonly Guid Film = Guid.NewGuid();
    private readonly Clock _clock = new();
    private readonly CastTracker _tracker;
    private readonly User _user = new("eva", "p", "p");
    private readonly List<SessionInfo> _live = [];
    private readonly Mock<ISessionManager> _manager = new();
    private readonly CastSessions _service;

    public CastTests()
    {
        _tracker = new CastTracker(_clock);
        _manager.Setup(m => m.Sessions).Returns(() => _live.ToList());
        _manager.Setup(m => m.LogSessionActivity(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<User>()))
            .ReturnsAsync((string client, string _, string device, string _, string _, User user) => _live.Find(s => s.Client == client) ?? Session(client, device, user?.Id ?? default));
        _manager.Setup(m => m.ReportSessionEnded(It.IsAny<string>())).Callback((string id) => _live.RemoveAll(s => s.Id == id));
        var library = new Mock<ILibraryManager>();
        library.Setup(l => l.GetItemById(Film)).Returns(new Movie { Id = Film, Name = "Film" });
        var users = new Mock<IUserManager>();
        users.Setup(u => u.GetUserById(_user.Id)).Returns(_user);
        var dtos = new Mock<IDtoService>();
        dtos.Setup(d => d.GetBaseItemDto(It.IsAny<BaseItem>(), It.IsAny<DtoOptions>(), It.IsAny<User>(), It.IsAny<BaseItem>())).Returns((BaseItem i, DtoOptions _, User _, BaseItem _) => new BaseItemDto { Id = i.Id });
        _service = new CastSessions(_tracker, _manager.Object, library.Object, users.Object, dtos.Object, NullLogger<CastSessions>.Instance);
    }

    private SessionInfo? Shown => _live.SingleOrDefault(s => s.Client == "Chromecast");

    private SessionInfo Session(string client, string device, Guid user)
    {
        var session = new SessionInfo(_manager.Object, NullLogger.Instance) { Id = Guid.NewGuid().ToString(), Client = client, DeviceId = device, UserId = user };
        _live.Add(session);
        return session;
    }

    private Task Request(string agent = Chromecast, string controller = "DynamicHls", string query = "?DeviceId=phone&runtimeTicks=600000000", Guid? item = null, ResourceExecutionDelegate? next = null)
    {
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("Jellyfin-UserId", _user.Id.ToString())])) };
        http.Request.Headers.UserAgent = agent;
        http.Request.QueryString = new QueryString(query);
        http.Connection.RemoteIpAddress = IPAddress.Parse("::ffff:10.0.0.9");
        var route = new RouteData(new RouteValueDictionary { ["controller"] = controller, ["itemId"] = (item ?? Film).ToString() });
        var context = new ResourceExecutingContext(new ActionContext(http, route, new ActionDescriptor()), [], []);
        return new CastFilter(_tracker).OnResourceExecutionAsync(context, next ?? (() => Task.FromResult(new ResourceExecutedContext(context, []))));
    }

    private Task Later(double seconds)
    {
        _clock.Time += TimeSpan.FromSeconds(seconds);
        return _service.SyncAsync();
    }

    [Fact]
    public async Task Playing_pausing_resuming_and_stopping_are_shown()
    {
        await Request();
        await Later(5);
        Assert.Equal((Film, false, 600000000L, _user.Id), (Shown!.NowPlayingItem.Id, Shown.PlayState.IsPaused, Shown.PlayState.PositionTicks!.Value, Shown.UserId));

        await Later(40);
        Assert.True(Shown!.PlayState.IsPaused);

        await Request();
        await Later(5);
        Assert.False(Shown!.PlayState.IsPaused);

        await Later(301);
        Assert.Null(Shown);
        Assert.Empty(_tracker.All);
    }

    [Theory]
    [InlineData("Mozilla/5.0 Chrome/140", "DynamicHls")]
    [InlineData(Chromecast, "Image")]
    public async Task Other_requests_are_ignored(string agent, string controller)
    {
        await Request(agent, controller);
        Assert.Empty(_tracker.All);
    }

    [Fact]
    public async Task Never_shown_twice_when_the_app_reports_it()
    {
        await Request();
        await Later(1);
        var phone = Session("Streamyfin", "phone", _user.Id);
        phone.NowPlayingItem = new BaseItemDto { Id = Film };
        await Later(1);
        Assert.Null(Shown);

        phone.NowPlayingItem = null;
        await Later(1);
        Assert.NotNull(Shown);
    }

    [Fact]
    public async Task Open_download_counts_as_playing_until_it_ends()
    {
        var download = new TaskCompletionSource<ResourceExecutedContext>();
        var request = Request(controller: "Videos", query: "?DeviceId=phone", next: () => download.Task);
        await Later(3600);
        Assert.False(Shown!.PlayState.IsPaused);

        download.SetException(new IOException("gone"));
        await Assert.ThrowsAsync<IOException>(() => request);
        await Later(301);
        Assert.Null(Shown);
    }

    [Fact]
    public async Task Unknown_items_and_endless_devices_are_not_shown()
    {
        await Request(item: Guid.NewGuid());
        await Later(1);
        Assert.Null(Shown);

        for (var i = 0; i < 200; i++)
        {
            await Request(query: "?DeviceId=d" + i);
        }

        Assert.Equal(CastTracker.MaxCasts, _tracker.All.Count);
    }

    private class Clock : TimeProvider
    {
        public DateTimeOffset Time { get; set; } = DateTimeOffset.UnixEpoch;

        public override DateTimeOffset GetUtcNow() => Time;
    }
}
