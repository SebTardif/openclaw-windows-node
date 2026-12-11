using System.Text.Json;
using OpenClaw.GatewayFixtureHost;
using OpenClaw.TestSupport.Gateway;

namespace OpenClaw.Tray.UITests;

public sealed partial class GatewayFixtureUiTests
{
    [GatewayFixtureUiFact]
    [Trait("Category", "GatewayFixture")]
    public async Task SharedOpeningStaysVisibleWhileCumulativeFramesStillSeparate()
    {
        await WithAppAsync(async run =>
        {
            await OpenCorrelationChatAsync(run);
            var proof = new List<object>();

            proof.Add(await ShowReplyAsync(run, "same-line",
                "What is the gateway doing?",
                "Checking.",
                "Checking the gateway status now.",
                "Checking the gateway status now."));
            proof.Add(await ShowReplyAsync(run, "newline",
                "What is the gateway doing now?",
                "Checking.",
                "Checking\nThe gateway status now.",
                "Checking\nThe gateway status now."));
            proof.Add(await ShowReplyAsync(run, "cumulative",
                "What's in the directory?",
                "Let me check the directory.",
                "Let me check the directory.\n\nThe directory is empty.",
                "The directory is empty."));
            const string preamble = "Let me check the directory thoroughly first.";
            const string tail = " extra duplicated tail content";
            proof.Add(await ShowReplyAsync(run, "late-delta",
                "Check the directory again.",
                preamble,
                preamble + "\n\nThe directory is empty.",
                "The directory is empty.",
                storedGrowth: preamble + tail));

            var json = JsonSerializer.Serialize(proof, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(Path.Combine(run.ArtifactsDirectory, "shared-opening-proof.json"), json);
            output.WriteLine(json);
        }, scenario: GatewayScenario.CreateBrowse(allowChatSend: true));
    }

    private int _fixtureChatRun;

    private async Task<object> ShowReplyAsync(
        GatewayFixtureRun run,
        string label,
        string prompt,
        string earlier,
        string frame,
        string expectedLater,
        string? storedGrowth = null)
    {
        await SendCorrelationPromptAsync(run, prompt);
        var runId = $"fixture-chat-{++_fixtureChatRun}";
        await PublishLifecycleAsync(run, runId, "start");
        await PublishChatDeltaAsync(run, runId, earlier);
        await WaitUiAsync(run, () => IsVisibleInTimeline(run, earlier), $"{label} earlier reply");
        if (storedGrowth is not null)
        {
            await PublishChatDeltaAsync(run, runId, storedGrowth);
            await WaitForAssistantAsync(run, $"{label} stored growth", texts =>
                texts.Length > 0 && texts[^1] == storedGrowth);
        }

        await run.Gateway.PublishChatRunEventAsync(GatewayScenario.MainSessionKey, runId,
            "tool", new { phase = "start", name = "status", toolCallId = $"{label}-tool" });
        await run.Gateway.PublishChatRunEventAsync(GatewayScenario.MainSessionKey, runId,
            "tool", new { phase = "result", name = "status", toolCallId = $"{label}-tool", result = "ok" });
        await run.Gateway.PublishChatContentAsync(GatewayScenario.MainSessionKey, runId,
            [new { type = "text", text = frame }], isFinal: true);

        var assistants = await WaitForAssistantAsync(run, $"{label} later reply", texts =>
            texts.Length >= 2 && texts[^1] == expectedLater && texts[^2] == (storedGrowth ?? earlier));
        Assert.Equal(expectedLater, assistants[^1]);
        await WaitUiAsync(run, () => IsVisibleInTimeline(run, expectedLater.Split('\n')[0]),
            $"{label} visible");
        await CaptureIfRequestedAsync(run, $"shared-opening-{label}.png");
        return new { label, runId, earlier, frame, expectedLater, assistants };
    }

    private static async Task<string[]> WaitForAssistantAsync(
        GatewayFixtureRun run, string description, Func<string[], bool> match)
    {
        string[] latest = [];
        try
        {
            await run.WaitForAsync(async () =>
            {
                var timeline = await CorrelationTimelineAsync(run);
                latest = timeline.GetProperty("entries").EnumerateArray()
                    .Where(entry => entry.GetProperty("kind").GetString() == "Assistant")
                    .Select(entry => entry.GetProperty("Text").GetString() ?? "")
                    .ToArray();
                return match(latest);
            }, description);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                description + " saw: " + string.Join(" | ", latest), ex);
        }
        return latest;
    }
}
