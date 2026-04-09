using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
using ZL.Print.WebAgent.Data;
using ZL.Print.WebAgent.Models;
using ZL.Print.WebAgent.Services;

namespace ZL.Print.Tests
{
    public class PrintDispatchServiceTests
    {
        [Fact]
        public async Task TryMarkProcessingAsync_ShouldAllowSingleWinnerUnderConcurrency()
        {
            await using var harness = await TestHarness.CreateAsync(new PrintDispatchOptions
            {
                DefaultMaxAttempts = 3,
                ProcessingTimeoutSeconds = 5
            });

            var enqueue = await harness.Service.EnqueueAsync(
                jobType: PrintJobType.Text,
                address: "127.0.0.1:9100",
                type: "tcp",
                protocol: "ZPL",
                payloadJson: "{\"content\":\"C1\"}",
                taskId: "dispatch-concurrent-1");

            var attempts = Enumerable.Range(0, 12)
                .Select(_ => harness.Service.TryMarkProcessingAsync(enqueue.JobId, CancellationToken.None));
            var results = await Task.WhenAll(attempts);

            Assert.Equal(1, results.Count(x => x));

            await using var scope = harness.Provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
            var job = await db.PrintDispatchJobs.AsNoTracking().FirstAsync(x => x.Id == enqueue.JobId);
            Assert.Equal(PrintDispatchStatus.Processing, job.Status);
        }

        [Fact]
        public async Task TryMarkProcessingAsync_ShouldMarkExpiredJob()
        {
            await using var harness = await TestHarness.CreateAsync(new PrintDispatchOptions
            {
                DefaultMaxAttempts = 3
            });

            var now = DateTime.UtcNow;
            var jobId = Guid.NewGuid().ToString("N");
            var taskId = "dispatch-expired-1";

            await using (var scope = harness.Provider.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
                db.PrintDispatchJobs.Add(new PrintDispatchJob
                {
                    Id = jobId,
                    TaskId = taskId,
                    JobType = PrintJobType.Text,
                    Address = "127.0.0.1:9100",
                    Type = "tcp",
                    Protocol = "ZPL",
                    PayloadJson = "{}",
                    Status = PrintDispatchStatus.Queued,
                    AttemptCount = 0,
                    MaxAttempts = 3,
                    NextAttemptAtUtc = now.AddSeconds(-5),
                    CreatedAtUtc = now.AddMinutes(-1),
                    UpdatedAtUtc = now.AddMinutes(-1),
                    ExpiresAtUtc = now.AddSeconds(-1)
                });
                await db.SaveChangesAsync();
            }

            var claimed = await harness.Service.TryMarkProcessingAsync(jobId, CancellationToken.None);
            Assert.False(claimed);

            await using (var scope = harness.Provider.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
                var job = await db.PrintDispatchJobs.AsNoTracking().FirstAsync(x => x.Id == jobId);
                Assert.Equal(PrintDispatchStatus.Expired, job.Status);
                Assert.NotNull(job.CompletedAtUtc);
            }
        }

        [Fact]
        public async Task RecoverStaleProcessingJobsAsync_ShouldRequeueOrExpireByDeadline()
        {
            await using var harness = await TestHarness.CreateAsync(new PrintDispatchOptions
            {
                ProcessingTimeoutSeconds = 2
            });

            var now = DateTime.UtcNow;
            var staleUpdatedAt = now.AddSeconds(-30);
            var requeueId = Guid.NewGuid().ToString("N");
            var expireId = Guid.NewGuid().ToString("N");

            await using (var scope = harness.Provider.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
                db.PrintDispatchJobs.AddRange(new[]
                {
                    new PrintDispatchJob
                    {
                        Id = requeueId,
                        TaskId = "dispatch-recover-requeue",
                        JobType = PrintJobType.Text,
                        Address = "127.0.0.1:9100",
                        Type = "tcp",
                        Protocol = "ZPL",
                        PayloadJson = "{}",
                        Status = PrintDispatchStatus.Processing,
                        AttemptCount = 1,
                        MaxAttempts = 3,
                        NextAttemptAtUtc = now,
                        CreatedAtUtc = now.AddMinutes(-10),
                        UpdatedAtUtc = staleUpdatedAt,
                        ExpiresAtUtc = now.AddMinutes(5),
                        ProcessingStartedAtUtc = now.AddMinutes(-1)
                    },
                    new PrintDispatchJob
                    {
                        Id = expireId,
                        TaskId = "dispatch-recover-expire",
                        JobType = PrintJobType.Text,
                        Address = "127.0.0.1:9100",
                        Type = "tcp",
                        Protocol = "ZPL",
                        PayloadJson = "{}",
                        Status = PrintDispatchStatus.Processing,
                        AttemptCount = 1,
                        MaxAttempts = 3,
                        NextAttemptAtUtc = now,
                        CreatedAtUtc = now.AddMinutes(-10),
                        UpdatedAtUtc = staleUpdatedAt,
                        ExpiresAtUtc = now.AddSeconds(-1),
                        ProcessingStartedAtUtc = now.AddMinutes(-1)
                    }
                });
                await db.SaveChangesAsync();
            }

            var recovered = await harness.Service.RecoverStaleProcessingJobsAsync(CancellationToken.None);
            Assert.Equal(2, recovered);

            await using (var scope = harness.Provider.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
                var states = await db.PrintDispatchJobs.AsNoTracking()
                    .Where(x => x.Id == requeueId || x.Id == expireId)
                    .ToDictionaryAsync(x => x.Id, x => x.Status);

                Assert.Equal(PrintDispatchStatus.Queued, states[requeueId]);
                Assert.Equal(PrintDispatchStatus.Expired, states[expireId]);
            }
        }

        [Fact]
        public async Task MarkFailureAsync_ShouldNotOverrideTerminalStatus()
        {
            await using var harness = await TestHarness.CreateAsync(new PrintDispatchOptions
            {
                DefaultMaxAttempts = 3
            });

            var now = DateTime.UtcNow;
            var jobId = Guid.NewGuid().ToString("N");

            await using (var scope = harness.Provider.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
                db.PrintDispatchJobs.Add(new PrintDispatchJob
                {
                    Id = jobId,
                    TaskId = "dispatch-terminal-keep-success",
                    JobType = PrintJobType.Text,
                    Address = "127.0.0.1:9100",
                    Type = "tcp",
                    Protocol = "ZPL",
                    PayloadJson = "{}",
                    Status = PrintDispatchStatus.Success,
                    AttemptCount = 2,
                    MaxAttempts = 3,
                    NextAttemptAtUtc = now,
                    CreatedAtUtc = now.AddMinutes(-1),
                    UpdatedAtUtc = now.AddMinutes(-1),
                    CompletedAtUtc = now.AddSeconds(-10)
                });
                await db.SaveChangesAsync();
            }

            var result = await harness.Service.MarkFailureAsync(jobId, "should-not-override", CancellationToken.None);
            Assert.True(result.IsDeadLetter);
            Assert.Equal(2, result.AttemptCount);

            await using (var scope = harness.Provider.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
                var job = await db.PrintDispatchJobs.AsNoTracking().FirstAsync(x => x.Id == jobId);
                Assert.Equal(PrintDispatchStatus.Success, job.Status);
                Assert.Equal(2, job.AttemptCount);
                Assert.True(string.IsNullOrWhiteSpace(job.LastError));
            }
        }

        [Fact]
        public async Task MarkSuccessAsync_ShouldOnlyApplyFromProcessing()
        {
            await using var harness = await TestHarness.CreateAsync(new PrintDispatchOptions
            {
                DefaultMaxAttempts = 3
            });

            var now = DateTime.UtcNow;
            var jobId = Guid.NewGuid().ToString("N");

            await using (var scope = harness.Provider.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
                db.PrintDispatchJobs.Add(new PrintDispatchJob
                {
                    Id = jobId,
                    TaskId = "dispatch-success-guard-queued",
                    JobType = PrintJobType.Text,
                    Address = "127.0.0.1:9100",
                    Type = "tcp",
                    Protocol = "ZPL",
                    PayloadJson = "{}",
                    Status = PrintDispatchStatus.Queued,
                    AttemptCount = 0,
                    MaxAttempts = 3,
                    NextAttemptAtUtc = now.AddMinutes(1),
                    CreatedAtUtc = now.AddMinutes(-1),
                    UpdatedAtUtc = now.AddMinutes(-1)
                });
                await db.SaveChangesAsync();
            }

            await harness.Service.MarkSuccessAsync(jobId, "should-not-apply", CancellationToken.None);

            await using (var scope = harness.Provider.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
                var job = await db.PrintDispatchJobs.AsNoTracking().FirstAsync(x => x.Id == jobId);
                Assert.Equal(PrintDispatchStatus.Queued, job.Status);
                Assert.Equal(0, job.AttemptCount);
                Assert.Null(job.CompletedAtUtc);
            }
        }

        [Fact]
        public async Task GetOverviewAsync_ShouldIncludeExpiredInTotalAndField()
        {
            await using var harness = await TestHarness.CreateAsync(new PrintDispatchOptions
            {
                DefaultMaxAttempts = 3
            });

            var now = DateTime.UtcNow;
            await using (var scope = harness.Provider.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
                db.PrintDispatchJobs.AddRange(new[]
                {
                    BuildJob("ov-queued", PrintDispatchStatus.Queued, now),
                    BuildJob("ov-processing", PrintDispatchStatus.Processing, now),
                    BuildJob("ov-success", PrintDispatchStatus.Success, now),
                    BuildJob("ov-dead", PrintDispatchStatus.DeadLetter, now),
                    BuildJob("ov-expired", PrintDispatchStatus.Expired, now)
                });
                await db.SaveChangesAsync();
            }

            var overview = await harness.Service.GetOverviewAsync(CancellationToken.None);
            Assert.Equal(1, overview.Queued);
            Assert.Equal(1, overview.Processing);
            Assert.Equal(1, overview.Success);
            Assert.Equal(1, overview.DeadLetter);
            Assert.Equal(1, overview.Expired);
            Assert.Equal(5, overview.Total);
        }

        private sealed class TestHarness : IAsyncDisposable
        {
            private TestHarness(ServiceProvider provider, SqliteConnection connection)
            {
                Provider = provider;
                Connection = connection;
                Service = new PrintDispatchService(
                    provider.GetRequiredService<IServiceScopeFactory>(),
                    provider.GetRequiredService<IOptions<PrintDispatchOptions>>(),
                    NullLogger<PrintDispatchService>.Instance);
            }

            public ServiceProvider Provider { get; }
            public SqliteConnection Connection { get; }
            public PrintDispatchService Service { get; }

            public static async Task<TestHarness> CreateAsync(PrintDispatchOptions options)
            {
                var connection = new SqliteConnection("Data Source=:memory:");
                await connection.OpenAsync();

                var services = new ServiceCollection();
                services.AddDbContext<PrintDbContext>(db => db.UseSqlite(connection));
                services.AddLogging();
                services.AddSingleton(Options.Create(options));

                var provider = services.BuildServiceProvider();
                await using var scope = provider.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
                await db.Database.EnsureCreatedAsync();

                return new TestHarness(provider, connection);
            }

            public async ValueTask DisposeAsync()
            {
                await Provider.DisposeAsync();
                await Connection.DisposeAsync();
            }
        }

        private static PrintDispatchJob BuildJob(string taskId, string status, DateTime now)
        {
            return new PrintDispatchJob
            {
                Id = Guid.NewGuid().ToString("N"),
                TaskId = taskId,
                JobType = PrintJobType.Text,
                Address = "127.0.0.1:9100",
                Type = "tcp",
                Protocol = "ZPL",
                PayloadJson = "{}",
                Status = status,
                AttemptCount = 0,
                MaxAttempts = 3,
                NextAttemptAtUtc = now,
                CreatedAtUtc = now.AddMinutes(-1),
                UpdatedAtUtc = now.AddMinutes(-1),
                CompletedAtUtc = status == PrintDispatchStatus.Success ||
                                 status == PrintDispatchStatus.DeadLetter ||
                                 status == PrintDispatchStatus.Expired
                    ? now
                    : null
            };
        }
    }
}
