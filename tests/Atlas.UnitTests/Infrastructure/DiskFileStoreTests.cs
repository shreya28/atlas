using System.Text;
using Atlas.Infrastructure.Email;
using Atlas.Infrastructure.Files;
using Atlas.SharedKernel.Files;
using AwesomeAssertions;
using MailKit.Security;
using Xunit;

namespace Atlas.UnitTests.Infrastructure;

public sealed class DiskFileStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"atlas-files-{Guid.NewGuid():N}");
    private readonly DiskFileStore _files;

    public DiskFileStoreTests() => _files = new DiskFileStore(_root);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Files_are_saved_replaced_read_from_anywhere_and_deleted()
    {
        await _files.SaveAsync("memories", "a/b/video.mp4", "first"u8.ToArray(), "video/mp4", Ct);
        await _files.SaveAsync("memories", "a/b/video.mp4", "second"u8.ToArray(), "video/mp4", Ct);

        (await _files.ReadAsync("memories", "a/b/video.mp4", Ct)).Should().Equal("second"u8.ToArray());
        await using (var stream = await _files.OpenAsync("memories", "a/b/video.mp4", Ct))
        {
            stream!.CanSeek.Should().BeTrue();
            stream.Position = 3;
            using var reader = new StreamReader(stream);
            (await reader.ReadToEndAsync(Ct)).Should().Be("ond");
        }

        Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Should().ContainSingle("no unfinished file is left behind");
        await _files.DeleteAsync("memories", "a/b/video.mp4", Ct);
        await _files.DeleteAsync("memories", "a/b/video.mp4", Ct);
        (await _files.OpenAsync("memories", "a/b/video.mp4", Ct)).Should().BeNull();
        (await _files.OpenAsync("never", "a", Ct)).Should().BeNull();
    }

    [Fact]
    public async Task Deleting_a_folder_leaves_its_neighbours()
    {
        await _files.SaveAsync("memories", "ab/1/photo.webp", [1], "image/webp", Ct);
        await _files.SaveAsync("memories", "ab/2/photo.webp", [2], "image/webp", Ct);
        await _files.SaveAsync("memories", "abc/1/photo.webp", [3], "image/webp", Ct);

        await _files.DeleteFolderAsync("memories", "ab", Ct);
        await _files.DeleteFolderAsync("memories", "ab", Ct);

        (await _files.OpenAsync("memories", "ab/2/photo.webp", Ct)).Should().BeNull();
        (await _files.ReadAsync("memories", "abc/1/photo.webp", Ct)).Should().Equal(3);
    }

    [Theory]
    [InlineData("../secret")]
    [InlineData("a/../../secret")]
    [InlineData("/etc/passwd")]
    [InlineData("C:/secret")]
    [InlineData("a\\..\\secret")]
    [InlineData("a//b")]
    [InlineData(".hidden")]
    [InlineData("a/")]
    public async Task No_name_leads_out_of_the_folder(string name)
    {
        await FluentActions.Awaiting(() => _files.OpenAsync("memories", name, Ct)).Should().ThrowAsync<ArgumentException>();
        await FluentActions.Awaiting(() => _files.DeleteFolderAsync("memories", name, Ct)).Should().ThrowAsync<ArgumentException>();
        await FluentActions.Awaiting(() => _files.SaveAsync("memories", name, Encoding.UTF8.GetBytes("x"), "text/plain", Ct)).Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task A_failed_upload_leaves_nothing_and_keeps_the_old_file()
    {
        await _files.SaveAsync("avatars", "a/b.webp", [1], "image/webp", Ct);
        await FluentActions.Awaiting(() => _files.SaveAsync("avatars", "a/b.webp", new BrokenStream(), "image/webp", Ct)).Should().ThrowAsync<IOException>();

        (await _files.ReadAsync("avatars", "a/b.webp", Ct)).Should().Equal(1);
        Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Should().ContainSingle();
    }

    [Theory]
    [InlineData(587, true, SecureSocketOptions.StartTls)]
    [InlineData(465, true, SecureSocketOptions.SslOnConnect)]
    [InlineData(1025, false, SecureSocketOptions.None)]
    public void Email_never_falls_back_to_an_open_connection(int port, bool tls, SecureSocketOptions expected) =>
        SmtpMailer.SecurityFor(new EmailOptions { Port = port, UseStartTls = tls }).Should().Be(expected);

    private sealed class BrokenStream : MemoryStream
    {
        public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken) => throw new IOException("The connection was lost.");
    }
}
