using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using ZL.Print.WebAgent.Data;

namespace ZL.Print.WebAgent.Services
{
    public class CounterService
    {
        private readonly PrintDbContext _db;
        private static readonly SemaphoreSlim _lock = new SemaphoreSlim(1, 1);

        public CounterService(PrintDbContext db)
        {
            _db = db;
        }

        public async Task<long> GetNextValueAsync(string key, string resetMode = "Never")
        {
            await _lock.WaitAsync();
            try
            {
                var counter = await _db.LabelCounters.FirstOrDefaultAsync(c => c.Key == key);
                if (counter == null)
                {
                    counter = new LabelCounter { Key = key, CurrentValue = 0, ResetMode = resetMode, LastReset = DateTime.UtcNow };
                    _db.LabelCounters.Add(counter);
                }

                bool shouldReset = false;
                var now = DateTime.UtcNow;
                if (counter.ResetMode == "Daily" && counter.LastReset.Date != now.Date) shouldReset = true;
                else if (counter.ResetMode == "Monthly" && (counter.LastReset.Month != now.Month || counter.LastReset.Year != now.Year)) shouldReset = true;
                else if (counter.ResetMode == "Yearly" && counter.LastReset.Year != now.Year) shouldReset = true;

                if (shouldReset)
                {
                    counter.CurrentValue = 0;
                    counter.LastReset = now;
                }

                counter.CurrentValue++;
                await _db.SaveChangesAsync();
                return counter.CurrentValue;
            }
            finally
            {
                _lock.Release();
            }
        }

        public async Task<long> PeekValueAsync(string key)
        {
            var counter = await _db.LabelCounters.AsNoTracking().FirstOrDefaultAsync(c => c.Key == key);
            if (counter == null) return 1;

            bool wouldReset = false;
            var now = DateTime.UtcNow;
            if (counter.ResetMode == "Daily" && counter.LastReset.Date != now.Date) wouldReset = true;
            else if (counter.ResetMode == "Monthly" && (counter.LastReset.Month != now.Month || counter.LastReset.Year != now.Year)) wouldReset = true;

            if (wouldReset) return 1;
            return counter.CurrentValue + 1;
        }
    }
}
