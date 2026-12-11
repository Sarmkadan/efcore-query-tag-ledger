using System.Data;
using System.Data.Common;

namespace EfCoreQueryTagLedger.Tests;

public sealed class StoredProcedureCommandTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void StoredProcedure_CommandText_IsNotRewritten()
    {
        var command = new FakeCommand("Blog_Insert", CommandType.StoredProcedure);

        Interceptor().Process(command);

        Assert.Equal("Blog_Insert", command.CommandText);
    }

    [Fact]
    public void StoredProcedure_IsRecordedAsExec()
    {
        Interceptor().Process(new FakeCommand("Blog_Insert", CommandType.StoredProcedure));

        var entry = Assert.Single(_db.Ledger.GetEntries("1.0.0"));
        Assert.Equal("EXEC BLOG_INSERT", entry.NormalizedSql);
        Assert.StartsWith("sql:", entry.SiteKey, StringComparison.Ordinal);
    }

    [Fact]
    public void TableDirect_IsNotRewritten()
    {
        var command = new FakeCommand("Blogs", CommandType.TableDirect);

        Interceptor().Process(command);

        Assert.Equal("Blogs", command.CommandText);
        Assert.Single(_db.Ledger.GetEntries("1.0.0"));
    }

    [Fact]
    public void TextCommand_IsStillCommented()
    {
        var command = new FakeCommand("SELECT * FROM Blogs", CommandType.Text);

        Interceptor().Process(command);

        Assert.StartsWith("-- query-ledger: fp=", command.CommandText, StringComparison.Ordinal);
        Assert.EndsWith("\nSELECT * FROM Blogs", command.CommandText, StringComparison.Ordinal);
    }

    [Fact]
    public void TextCommand_CommentDisabled_Untouched()
    {
        var command = new FakeCommand("SELECT * FROM Blogs", CommandType.Text);

        Interceptor(o => o.Comment(false)).Process(command);

        Assert.Equal("SELECT * FROM Blogs", command.CommandText);
        Assert.Single(_db.Ledger.GetEntries("1.0.0"));
    }

    [Fact]
    public void StoredProcedure_RecordedTwice_HitCount2()
    {
        var interceptor = Interceptor();

        interceptor.Process(new FakeCommand("Blog_Insert", CommandType.StoredProcedure));
        interceptor.Process(new FakeCommand("Blog_Insert", CommandType.StoredProcedure));

        Assert.Equal(2, Assert.Single(_db.Ledger.GetEntries("1.0.0")).HitCount);
    }

    [Fact]
    public void SchemaQualifiedProcedure_KeepsDot()
    {
        Interceptor().Process(new FakeCommand("dbo.Blog_Insert", CommandType.StoredProcedure));

        Assert.Equal("EXEC DBO.BLOG_INSERT", Assert.Single(_db.Ledger.GetEntries("1.0.0")).NormalizedSql);
    }

    private CallSiteTagInterceptor Interceptor(Action<QueryLedgerOptions>? configure = null)
    {
        var options = new QueryLedgerOptions().Build("1.0.0").StackWalk(false);
        configure?.Invoke(options);
        return new CallSiteTagInterceptor(options, _db.Ledger);
    }

    /// <summary>
    /// A minimal command for driving <see cref="CallSiteTagInterceptor.Process"/>; only text and type are used.
    /// </summary>
    private sealed class FakeCommand(string commandText, CommandType commandType) : DbCommand
    {
        private string _commandText = commandText;

        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string CommandText
        {
            get => _commandText;
            set => _commandText = value ?? string.Empty;
        }

        public override CommandType CommandType { get; set; } = commandType;

        public override int CommandTimeout { get; set; }

        public override bool DesignTimeVisible { get; set; }

        public override UpdateRowSource UpdatedRowSource { get; set; }

        protected override DbConnection? DbConnection { get; set; }

        protected override DbParameterCollection DbParameterCollection => throw new NotSupportedException();

        protected override DbTransaction? DbTransaction { get; set; }

        public override void Cancel() => throw new NotSupportedException();

        public override int ExecuteNonQuery() => throw new NotSupportedException();

        public override object? ExecuteScalar() => throw new NotSupportedException();

        public override void Prepare() => throw new NotSupportedException();

        protected override DbParameter CreateDbParameter() => throw new NotSupportedException();

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => throw new NotSupportedException();
    }
}
