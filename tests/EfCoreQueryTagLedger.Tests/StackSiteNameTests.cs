using EfCoreQueryTagLedger.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EfCoreQueryTagLedger.Tests.Infrastructure
{
    /// <summary>
    /// Base repository whose query execution frames are infrastructure, not the business call site.
    /// </summary>
    public abstract class RepositoryBase<TEntity>
        where TEntity : class
    {
        protected static List<TEntity> Materialize(IQueryable<TEntity> query) => query.ToList();
    }
}

namespace EfCoreQueryTagLedger.Tests
{
    public sealed class BlogRepository(BlogContext context) : RepositoryBase<Blog>
    {
        public List<Blog> LoadBlogs() => Materialize(context.Blogs);
    }

    /// <summary>
    /// Untagged queries must resolve to the user method that issued them, including when the issuing frame is a
    /// compiler-generated async state machine, lambda, local function, iterator, or a generic base-class caller.
    /// </summary>
    public sealed class StackSiteNameTests : IDisposable
    {
        private static readonly int[] Thresholds = [1, 2, 3];

        private readonly TestDb _db = new();

        public void Dispose() => _db.Dispose();

        [Fact]
        public async Task AsyncMethod_AfterSeveralAwaits_ReportsAsyncMethod()
        {
            using (var ctx = _db.Create("1.0.0"))
            {
                _ = await CountAfterAwaitsAsync(ctx);
            }

            AssertSite(nameof(CountAfterAwaitsAsync));
        }

        [Fact]
        public void LambdaInsideLinqToObjectsSelect_ReportsEnclosingMethod()
        {
            using (var ctx = _db.Create("1.0.0"))
            {
                _ = Thresholds.Select(min => ctx.Blogs.Count(b => b.Rating >= min)).ToList();
            }

            AssertSite(nameof(LambdaInsideLinqToObjectsSelect_ReportsEnclosingMethod));
        }

        [Fact]
        public void LocalFunction_ReportsEnclosingMethod()
        {
            using (var ctx = _db.Create("1.0.0"))
            {
                int Count() => ctx.Blogs.Count();
                _ = Count();
            }

            AssertSite(nameof(LocalFunction_ReportsEnclosingMethod));
        }

        [Fact]
        public async Task AsyncLocalFunction_ReportsEnclosingMethod()
        {
            using (var ctx = _db.Create("1.0.0"))
            {
                async Task<int> CountAsync()
                {
                    await Task.Yield();
                    await Task.Delay(1);
                    return await ctx.Blogs.CountAsync();
                }

                _ = await CountAsync();
            }

            AssertSite(nameof(AsyncLocalFunction_ReportsEnclosingMethod));
        }

        [Fact]
        public void GenericRepositoryBase_IgnoredNamespace_ReportsDerivedCaller()
        {
            using (var ctx = _db.Create("1.0.0", o => o.IgnoreNamespace("EfCoreQueryTagLedger.Tests.Infrastructure")))
            {
                _ = new BlogRepository(ctx).LoadBlogs();
            }

            AssertSite(nameof(BlogRepository.LoadBlogs));
        }

        [Fact]
        public void IteratorMethod_YieldReturn_ReportsIteratorMethod()
        {
            using (var ctx = _db.Create("1.0.0"))
            {
                _ = StreamRatings(ctx).ToList();
            }

            AssertSite(nameof(StreamRatings));
        }

        private static async Task<int> CountAfterAwaitsAsync(BlogContext ctx)
        {
            await Task.Yield();
            await Task.Delay(1);
            await Task.Yield();
            return await ctx.Blogs.CountAsync();
        }

        private static IEnumerable<int> StreamRatings(BlogContext ctx)
        {
            var ratings = ctx.Blogs.Select(b => b.Rating).ToList();
            foreach (var rating in ratings)
            {
                yield return rating;
            }
        }

        private void AssertSite(string member)
        {
            var entry = Assert.Single(_db.Ledger.GetEntries("1.0.0"));
            Assert.Equal("StackSiteNameTests.cs#" + member, entry.SiteKey);
            Assert.StartsWith("StackSiteNameTests.cs:", entry.Location, StringComparison.Ordinal);
        }
    }
}
