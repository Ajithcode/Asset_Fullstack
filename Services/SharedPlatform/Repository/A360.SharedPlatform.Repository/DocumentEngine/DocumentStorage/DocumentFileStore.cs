using System.Security.Cryptography;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.GridFS;

namespace A360.SharedPlatform.Repository.DocumentEngine.DocumentStorage;

/// <summary>A file kept in the store: its id, size in bytes and SHA-256 (hex, lower case).</summary>
public sealed record StoredFile(string Id, long Size, string Sha256);

/// <summary>The file is bigger than allowed.</summary>
public sealed class DocumentFileTooLargeException(long maxBytes) : Exception($"The file is larger than {maxBytes} bytes.")
{
    public long MaxBytes { get; } = maxBytes;
}

/// <summary>
/// Document files in MongoDB GridFS (bucket platform_document_files): kept in the database, so they are backed up with it
/// and served only through the Document Engine's access checks. GridFS isn't part of transactions: files are stored
/// first, and removed again when the document can't be saved.
/// </summary>
public sealed class DocumentFileStore(IMongoDatabase database)
{
    public const string BucketName = "platform_document_files";

    private readonly GridFSBucket _bucket = new(database, new GridFSBucketOptions { BucketName = BucketName });

    public async Task<StoredFile> UploadAsync(
        Stream content, string fileName, string contentType, string? clientId, long maxBytes, CancellationToken cancellationToken = default)
    {
        await using var counted = new HashingStream(content, maxBytes);
        var options = new GridFSUploadOptions
        {
            Metadata = new BsonDocument { { "content_type", contentType }, { "client_id", clientId is null ? BsonNull.Value : clientId } }
        };
        var id = await _bucket.UploadFromStreamAsync(fileName, counted, options, cancellationToken);
        return new StoredFile(id.ToString(), counted.Length, counted.Hash());
    }

    /// <summary>The file's content; null when it isn't there.</summary>
    public async Task<Stream?> OpenAsync(string id, CancellationToken cancellationToken = default)
    {
        if (!ObjectId.TryParse(id, out var fileId))
        {
            return null;
        }

        try
        {
            return await _bucket.OpenDownloadStreamAsync(fileId, new GridFSDownloadOptions { Seekable = true }, cancellationToken);
        }
        catch (GridFSFileNotFoundException)
        {
            return null;
        }
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        if (!ObjectId.TryParse(id, out var fileId))
        {
            return;
        }

        try
        {
            await _bucket.DeleteAsync(fileId, cancellationToken);
        }
        catch (GridFSFileNotFoundException)
        {
            // Already gone.
        }
    }

    /// <summary>Bytes the client's files take in the store (every version's file, once).</summary>
    public async Task<long> UsedBytesAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var files = database.GetCollection<BsonDocument>(BucketName + ".files");
        var match = string.IsNullOrWhiteSpace(clientId) ? new BsonDocument() : new BsonDocument("metadata.client_id", clientId);
        var result = await files.Aggregate().Match(match).Group(new BsonDocument { { "_id", BsonNull.Value }, { "bytes", new BsonDocument("$sum", "$length") } })
            .FirstOrDefaultAsync(cancellationToken);
        return result is not null && result["bytes"].IsNumeric ? result["bytes"].ToInt64() : 0;
    }

    /// <summary>Reads through, counting and hashing, and stops at the size limit.</summary>
    private sealed class HashingStream(Stream inner, long maxBytes) : Stream
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private long _length;

        public override long Length => _length;

        public string Hash() => Convert.ToHexString(_hash.GetHashAndReset()).ToLowerInvariant();

        public override int Read(byte[] buffer, int offset, int count) => Took(buffer.AsSpan(offset, inner.Read(buffer, offset, count)));

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            var read = await inner.ReadAsync(buffer.AsMemory(offset, count), cancellationToken);
            return Took(buffer.AsSpan(offset, read));
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await inner.ReadAsync(buffer, cancellationToken);
            return Took(buffer.Span[..read]);
        }

        private int Took(ReadOnlySpan<byte> read)
        {
            _length += read.Length;
            if (_length > maxBytes)
            {
                throw new DocumentFileTooLargeException(maxBytes);
            }

            _hash.AppendData(read);
            return read.Length;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Position { get => _length; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) _hash.Dispose();
            base.Dispose(disposing);
        }
    }
}
