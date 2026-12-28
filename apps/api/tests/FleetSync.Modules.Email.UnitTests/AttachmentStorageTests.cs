using System.Text;
using FleetSync.Modules.Email.Infrastructure.Storage;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace FleetSync.Modules.Email.UnitTests;

/// <summary>
/// The local attachment spool: files saved under <c>yyyy/MM/{guid}.bin</c> below the spool folder, and storage keys
/// that try to leave that folder are refused.
/// </summary>
public sealed class AttachmentStorageTests : IDisposable
{
    private readonly string _root = TestData.TempFolder();
    private readonly FileSystemAttachmentStorage _storage;

    public AttachmentStorageTests()
    {
        var options = new EmailOptions { AttachmentSpoolPath = "spool" };
        _storage = new FileSystemAttachmentStorage(
            Options.Create(options), TestData.Environment(_root), new FakeTimeProvider(TestData.Now));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task A_saved_file_can_be_read_back_and_deleted()
    {
        var key = await _storage.SaveAsync(new MemoryStream(Encoding.UTF8.GetBytes("proof of delivery")));

        Assert.Matches(@"^2026/12/[0-9a-f]{32}\.bin$", key);
        Assert.True(File.Exists(Path.Combine(_root, "spool", key)));

        await using (var stream = await _storage.OpenReadAsync(key))
        {
            Assert.NotNull(stream);
            using var reader = new StreamReader(stream);
            Assert.Equal("proof of delivery", await reader.ReadToEndAsync());
        }

        await _storage.DeleteAsync(key);
        Assert.Null(await _storage.OpenReadAsync(key));
    }

    [Fact]
    public async Task Each_save_gets_its_own_key()
    {
        var first = await _storage.SaveAsync(new MemoryStream([1]));
        var second = await _storage.SaveAsync(new MemoryStream([2]));

        Assert.NotEqual(first, second);
    }

    [Fact]
    public async Task A_missing_file_reads_as_null_and_deletes_quietly()
    {
        Assert.Null(await _storage.OpenReadAsync("2026/12/missing.bin"));
        await _storage.DeleteAsync("2026/12/missing.bin");
        await _storage.DeleteAsync("");
    }

    [Theory]
    [InlineData("../outside.bin")]
    [InlineData("2026/../../outside.bin")]
    [InlineData("..")]
    public async Task Keys_that_leave_the_spool_folder_are_refused(string key)
    {
        File.WriteAllText(Path.Combine(_root, "outside.bin"), "secret");

        await Assert.ThrowsAsync<InvalidOperationException>(() => _storage.OpenReadAsync(key));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _storage.DeleteAsync(key));
        Assert.True(File.Exists(Path.Combine(_root, "outside.bin")));
    }

    [Fact]
    public async Task Absolute_keys_are_refused()
    {
        var absolute = Path.Combine(_root, "outside.bin");

        await Assert.ThrowsAsync<InvalidOperationException>(() => _storage.OpenReadAsync(absolute));
    }
}
