using DiscordGeminiAdmin.Application.Dependencies.Audio;
using DiscordGeminiAdmin.Application.UseCases.Music;
using DiscordGeminiAdmin.SharedKernel;
using FluentResults;
using NSubstitute;
using Shouldly;

namespace DiscordGeminiAdmin.Tests.UseCases;

public sealed class MusicUseCaseTests
{
    private readonly IMusicPlayerService _music = Substitute.For<IMusicPlayerService>();
    private readonly GuildId _guildId = GuildId.From(42);

    private static MusicTrackDto SampleTrack(string title = "Numb") =>
        new(title, "Linkin Park", TimeSpan.FromMinutes(3), new Uri("https://youtu.be/kXYiU_JCYtU"), null, "youtube", false);

    private static MusicPlayerStateDto DisconnectedState() =>
        new(false, false, null, 100, MusicRepeatMode.Off, MusicFilterPreset.Off, TimeSpan.Zero, null, 0, [], 1, 1);

    private static MusicPlayerStateDto PlayingInChannel(ulong voiceChannelId, MusicRepeatMode repeat = MusicRepeatMode.Off, int volume = 100) =>
        new(true, false, voiceChannelId, volume, repeat, MusicFilterPreset.Off, TimeSpan.FromSeconds(30), SampleTrack(), 2, [], 1, 1);

    [Fact]
    public async Task PlayMusic_WithoutVoiceChannel_ReturnsV102()
    {
        var result = await MusicUseCase.Handle(
            new PlayMusic(_guildId, UserVoiceChannelId: null, "Linkin Park Numb"),
            _music,
            CancellationToken.None);

        result.ShouldHaveErrorCode("V102");
        await _music.DidNotReceiveWithAnyArgs().PlayAsync(_guildId, 0, string.Empty, false, false, CancellationToken.None);
    }

    [Theory]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://127.0.0.1:2333/version")]
    [InlineData("http://localhost:5432/test")]
    [InlineData("https://192.168.1.1/stream.mp3")]
    [InlineData("https://evil-internal-host.local/audio.ogg")]
    [InlineData("file:///etc/passwd")]
    public async Task PlayMusic_BlocksSsrfAndUntrustedUrls_WithV104(string maliciousUrl)
    {
        var result = await MusicUseCase.Handle(
            new PlayMusic(_guildId, UserVoiceChannelId: 777, maliciousUrl),
            _music,
            CancellationToken.None);

        result.ShouldHaveErrorCode("V104");
        await _music.DidNotReceiveWithAnyArgs().PlayAsync(_guildId, 0, string.Empty, false, false, CancellationToken.None);
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=kXYiU_JCYtU")]
    [InlineData("https://music.youtube.com/watch?v=kXYiU_JCYtU")]
    [InlineData("https://youtu.be/kXYiU_JCYtU")]
    [InlineData("https://soundcloud.com/artist/track")]
    [InlineData("https://music.yandex.ru/album/100/track/200")]
    [InlineData("https://artist.bandcamp.com/track/song")]
    public async Task PlayMusic_AllowsTrustedMusicPlatformUrls(string safeUrl)
    {
        _music.GetStateAsync(_guildId, 1, Arg.Any<CancellationToken>()).Returns(DisconnectedState());
        _music.PlayAsync(_guildId, 777UL, safeUrl, true, false, Arg.Any<CancellationToken>())
            .Returns(Result.Ok(new MusicPlayResultDto(false, null, 1, SampleTrack(), true, 0, TimeSpan.FromMinutes(3))));

        var result = await MusicUseCase.Handle(
            new PlayMusic(_guildId, 777UL, safeUrl),
            _music,
            CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value.StartedImmediately.ShouldBeTrue();
    }

    [Fact]
    public async Task Controls_RejectDifferentVoiceChannelForRegularMember_WithV103_ButAllowModerator()
    {
        _music.GetStateAsync(_guildId, 1, Arg.Any<CancellationToken>()).Returns(PlayingInChannel(100UL));
        _music.StopAndDisconnectAsync(_guildId, Arg.Any<CancellationToken>()).Returns(Result.Ok());

        // Обычный участник в другом канале (200 != 100) получает отказ V103
        var denied = await MusicUseCase.Handle(
            new StopMusic(_guildId, UserVoiceChannelId: 200UL, IsModerator: false),
            _music,
            CancellationToken.None);
        denied.ShouldHaveErrorCode("V103");
        await _music.DidNotReceive().StopAndDisconnectAsync(_guildId, Arg.Any<CancellationToken>());

        // Модератор может остановить плеер даже вне голосового канала
        var allowedMod = await MusicUseCase.Handle(
            new StopMusic(_guildId, UserVoiceChannelId: null, IsModerator: true),
            _music,
            CancellationToken.None);
        allowedMod.IsSuccess.ShouldBeTrue();
        await _music.Received(1).StopAndDisconnectAsync(_guildId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PlayRadio_ResolvesRussianAndEnglishPresets()
    {
        _music.GetStateAsync(_guildId, 1, Arg.Any<CancellationToken>()).Returns(DisconnectedState());
        _music.PlayAsync(_guildId, 555UL, Arg.Any<string>(), false, false, Arg.Any<CancellationToken>())
            .Returns(Result.Ok(new MusicPlayResultDto(false, null, 1, SampleTrack("Synthwave Mix"), true, 0, TimeSpan.FromHours(1))));

        var result = await MusicUseCase.Handle(
            new PlayRadio(_guildId, 555UL, "синтвейв"),
            _music,
            CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Station.Key.ShouldBe("synthwave");
    }

    [Theory]
    [InlineData("90", 90, false)]
    [InlineData("1:30", 90, false)]
    [InlineData("01:02:03", 3723, false)]
    [InlineData("+30", 30, true)]
    [InlineData("-15", -15, true)]
    public void ParseSeekExpression_ParsesValidFormats(string expr, double expectedSeconds, bool expectedRelative)
    {
        var parsed = MusicQuerySanitizer.ParseSeekExpression(expr);
        parsed.IsSuccess.ShouldBeTrue();
        parsed.Value.Value.TotalSeconds.ShouldBe(expectedSeconds);
        parsed.Value.IsRelative.ShouldBe(expectedRelative);
    }

    [Theory]
    [InlineData("")]
    [InlineData("invalid")]
    [InlineData("-999999999999999999999999")]
    public void ParseSeekExpression_RejectsInvalidInput_WithV204(string badExpr)
    {
        var parsed = MusicQuerySanitizer.ParseSeekExpression(badExpr);
        parsed.ShouldHaveErrorCode("V204");
    }

    [Fact]
    public async Task CycleRepeat_And_AdjustVolume_And_Filter_WorkCorrectly()
    {
        _music.GetStateAsync(_guildId, 1, Arg.Any<CancellationToken>())
            .Returns(PlayingInChannel(100UL, repeat: MusicRepeatMode.Track, volume: 90));
        _music.SetRepeatModeAsync(_guildId, MusicRepeatMode.Queue, Arg.Any<CancellationToken>())
            .Returns(Result.Ok(MusicRepeatMode.Queue));
        _music.SetVolumeAsync(_guildId, 105, Arg.Any<CancellationToken>())
            .Returns(Result.Ok(105));
        _music.ApplyFilterAsync(_guildId, MusicFilterPreset.Nightcore, Arg.Any<CancellationToken>())
            .Returns(Result.Ok(MusicFilterPreset.Nightcore));

        var rep = await MusicUseCase.Handle(new CycleMusicRepeat(_guildId, 100UL, false), _music, CancellationToken.None);
        rep.IsSuccess.ShouldBeTrue();
        rep.Value.ShouldBe(MusicRepeatMode.Queue);

        var vol = await MusicUseCase.Handle(new AdjustMusicVolume(_guildId, +15, 100UL, false), _music, CancellationToken.None);
        vol.IsSuccess.ShouldBeTrue();
        vol.Value.ShouldBe(105);

        var flt = await MusicUseCase.Handle(new ApplyMusicFilter(_guildId, MusicFilterPreset.Nightcore, 100UL, false), _music, CancellationToken.None);
        flt.IsSuccess.ShouldBeTrue();
        flt.Value.ShouldBe(MusicFilterPreset.Nightcore);
    }
}
