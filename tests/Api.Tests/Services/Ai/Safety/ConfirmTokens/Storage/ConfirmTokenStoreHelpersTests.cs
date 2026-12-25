using Azure;
using Azure.Data.Tables;
using AwesomeAssertions;
using Moq;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.Storage;

namespace RajFinancial.Api.Tests.Services.Ai.Safety.ConfirmTokens.Storage;

/// <summary>
/// PR-C R8: covers the per-batch best-effort swallow used by
/// <see cref="TableStorageConfirmationTokenStore"/>'s expired-token cleanup
/// sweep. Mirrors the rate-limit store's <c>SubmitDeleteBatchAsync</c>
/// precedent — a single failed batch must not abort the whole sweep.
/// </summary>
public sealed class ConfirmTokenStoreHelpersTests
{
    [Fact]
    public async Task TrySubmitBatchAsync_OnRequestFailedException_InvokesCallbackAndReturnsZero()
    {
        var ex = new RequestFailedException(status: 503, message: "transient");
        var tableClient = new Mock<TableClient>();
        tableClient
            .Setup(c => c.SubmitTransactionAsync(
                It.IsAny<IEnumerable<TableTransactionAction>>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(ex);

        var batch = new List<TableTransactionAction>
        {
            new(TableTransactionActionType.Delete, new TableEntity("p", "r1"), ETag.All),
            new(TableTransactionActionType.Delete, new TableEntity("p", "r2"), ETag.All),
        };

        RequestFailedException? captured = null;
        int capturedSize = -1;

        var deleted = await ConfirmTokenStoreHelpers.TrySubmitBatchAsync(
            tableClient.Object,
            batch,
            (e, size) => { captured = e; capturedSize = size; },
            CancellationToken.None);

        deleted.Should().Be(0);
        captured.Should().BeSameAs(ex);
        capturedSize.Should().Be(2);
    }

    [Fact]
    public async Task TrySubmitBatchAsync_OnSuccess_ReturnsBatchCountAndDoesNotInvokeCallback()
    {
        var tableClient = new Mock<TableClient>();
        tableClient
            .Setup(c => c.SubmitTransactionAsync(
                It.IsAny<IEnumerable<TableTransactionAction>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Azure.Response<IReadOnlyList<Response>>)null!);

        var batch = new List<TableTransactionAction>
        {
            new(TableTransactionActionType.Delete, new TableEntity("p", "r1"), ETag.All),
            new(TableTransactionActionType.Delete, new TableEntity("p", "r2"), ETag.All),
            new(TableTransactionActionType.Delete, new TableEntity("p", "r3"), ETag.All),
        };

        var callbackInvoked = false;

        var deleted = await ConfirmTokenStoreHelpers.TrySubmitBatchAsync(
            tableClient.Object,
            batch,
            (_, _) => callbackInvoked = true,
            CancellationToken.None);

        deleted.Should().Be(3);
        callbackInvoked.Should().BeFalse();
    }
}
