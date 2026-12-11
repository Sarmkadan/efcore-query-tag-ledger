using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace XunitHelpers
{
    public static class Probe
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static StackTrace Capture() => new StackTrace(0, true);
    }
}

// The global namespace is the point of this probe: it must have no namespace prefix at all.
[SuppressMessage("Design", "CA1050:Declare types in namespaces")]
public static class NpgsqlOrderRepository
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static StackTrace Capture() => new StackTrace(0, true);
}

namespace EfCoreQueryTagLedger.Tests
{
    namespace DataImport
    {
        public static class Loader
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            public static StackTrace Capture() => new StackTrace(0, true);
        }
    }

    namespace Data
    {
        public static class Repo
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            public static StackTrace Capture() => new StackTrace(0, true);
        }
    }

    public class NamespaceBoundaryTests
    {
        [Fact]
        public void FrameworkLookalikeNamespace_IsUserCode()
        {
            var resolver = new CallSiteResolver(new QueryLedgerOptions());
            var site = resolver.FromStack(XunitHelpers.Probe.Capture());
            Assert.NotNull(site);
            Assert.Equal("Capture", site!.Member);
            Assert.Equal("NamespaceBoundaryTests.cs", site.File);
        }

        [Fact]
        public void FrameworkLookalikeTypeName_IsUserCode()
        {
            var resolver = new CallSiteResolver(new QueryLedgerOptions());
            var site = resolver.FromStack(NpgsqlOrderRepository.Capture());
            Assert.NotNull(site);
            Assert.Equal("Capture", site!.Member);
            Assert.Equal("NamespaceBoundaryTests.cs", site.File);
        }

        [Fact]
        public void IgnoreNamespace_DoesNotMatchSiblingNamespace()
        {
            var resolver = new CallSiteResolver(new QueryLedgerOptions().IgnoreNamespace("EfCoreQueryTagLedger.Tests.Data"));

            var sibling = resolver.FromStack(DataImport.Loader.Capture());
            Assert.NotNull(sibling);
            Assert.Equal("Capture", sibling!.Member);

            var child = resolver.FromStack(Data.Repo.Capture());
            Assert.NotNull(child);
            Assert.Equal(nameof(IgnoreNamespace_DoesNotMatchSiblingNamespace), child!.Member);
        }

        [Fact]
        public void IgnoreNamespace_ExactTypeName_IsIgnored()
        {
            var resolver = new CallSiteResolver(new QueryLedgerOptions().IgnoreNamespace("EfCoreQueryTagLedger.Tests.Data.Repo"));
            var site = resolver.FromStack(Data.Repo.Capture());
            Assert.NotNull(site);
            Assert.Equal(nameof(IgnoreNamespace_ExactTypeName_IsIgnored), site!.Member);
        }
    }
}
