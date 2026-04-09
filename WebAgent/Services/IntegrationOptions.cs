namespace ZL.Print.WebAgent.Services
{
    public class TelemetryOptions
    {
        public bool Enabled { get; set; }
        public string Endpoint { get; set; } = string.Empty;
        public int FlushIntervalMs { get; set; } = 5000;
        public int BatchSize { get; set; } = 20;
        public int RetryBaseDelaySeconds { get; set; } = 5;
        public int RetryMaxDelaySeconds { get; set; } = 60;
        public int MaxAttempts { get; set; } = 5;
    }

    public class CloudBridgeOptions
    {
        public bool Enabled { get; set; }
        public string ServerUrl { get; set; } = string.Empty;
        public string AgentId { get; set; } = "atomprint-local-agent";
        public int PollIntervalMs { get; set; } = 5000;
        public int MaxJobsPerPoll { get; set; } = 5;
        public string ClaimPath { get; set; } = "/api/cloudbridge/jobs/claim";
        public string AckPath { get; set; } = "/api/cloudbridge/jobs/ack";
    }
}
