// Copyright (c) RAJ Financial. All rights reserved.

namespace RajFinancial.Client.Core.Tests.ViewModels;

using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using RajFinancial.Client.App.ViewModels;
using RajFinancial.Client.Core.Services.Api;
using RajFinancial.Shared.Contracts.Ai;

/// <summary>
/// Unit tests for <see cref="AiAskViewModel"/> — exercises submit/guard/busy/error/cite
/// behavior against a substituted <see cref="IApiClient"/>. The VM is a plain
/// <c>ObservableObject</c> with no Avalonia dependencies, so it can be hosted in this
/// headless test project.
/// </summary>
public class AiAskViewModelTests
{
    private static AiAskViewModel CreateVm(IApiClient client)
        => new(client, NullLogger<AiAskViewModel>.Instance);

    private static AiAnsweredQuestion AnswerWith(params (string id, string label, decimal value)[] citations)
        => new()
        {
            Question = "What is my net worth?",
            Answer = "Your net worth is $123,456.",
            Citations = citations
                .Select(c => new AiCitation { SourceId = c.id, SourceLabel = c.label, Value = c.value, CurrencyCode = "USD" })
                .ToList(),
        };

    [Fact]
    public void CanAsk_IsFalse_WhenQuestionIsBlank()
    {
        var client = Substitute.For<IApiClient>();
        var vm = CreateVm(client);

        vm.AskCommand.CanExecute(null).Should().BeFalse();

        vm.Question = "   ";
        vm.AskCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public void CanAsk_IsTrue_OnceQuestionHasContent()
    {
        var client = Substitute.For<IApiClient>();
        var vm = CreateVm(client);

        vm.Question = "What is compound interest?";

        vm.AskCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task AskCommand_DoesNotCallApi_WhenQuestionIsBlank()
    {
        var client = Substitute.For<IApiClient>();
        var vm = CreateVm(client);

        await vm.AskCommand.ExecuteAsync(null);

        await client.DidNotReceive().AskAsync(Arg.Any<AiAskRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AskCommand_HappyPath_PopulatesAnswerAndCitations()
    {
        var client = Substitute.For<IApiClient>();
        var response = AnswerWith(("acct-1", "401k Vanguard", 123_456m));
        client.AskAsync(Arg.Any<AiAskRequest>(), Arg.Any<CancellationToken>())
            .Returns(response);

        var vm = CreateVm(client);
        vm.Question = "What is my net worth?";

        await vm.AskCommand.ExecuteAsync(null);

        vm.Answer.Should().Be("Your net worth is $123,456.");
        vm.EchoedQuestion.Should().Be("What is my net worth?");
        vm.Citations.Should().ContainSingle().Which.SourceLabel.Should().Be("401k Vanguard");
        vm.HasAnswer.Should().BeTrue();
        vm.HasCitations.Should().BeTrue();
        vm.HasError.Should().BeFalse();
        vm.ErrorMessage.Should().BeEmpty();
        vm.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task AskCommand_AnswerWithoutCitations_SetsHasCitationsFalse()
    {
        var client = Substitute.For<IApiClient>();
        client.AskAsync(Arg.Any<AiAskRequest>(), Arg.Any<CancellationToken>())
            .Returns(AnswerWith());

        var vm = CreateVm(client);
        vm.Question = "What is compound interest?";

        await vm.AskCommand.ExecuteAsync(null);

        vm.HasAnswer.Should().BeTrue();
        vm.HasCitations.Should().BeFalse();
        vm.Citations.Should().BeEmpty();
    }

    [Fact]
    public async Task AskCommand_TrimsQuestion_BeforeSubmitting()
    {
        AiAskRequest? captured = null;
        var client = Substitute.For<IApiClient>();
        client.AskAsync(Arg.Do<AiAskRequest>(r => captured = r), Arg.Any<CancellationToken>())
            .Returns(AnswerWith());

        var vm = CreateVm(client);
        vm.Question = "   What is my net worth?   ";

        await vm.AskCommand.ExecuteAsync(null);

        captured.Should().NotBeNull();
        captured!.Question.Should().Be("What is my net worth?");
    }

    [Fact]
    public async Task AskCommand_ClearsPreviousCitations_OnSubsequentCall()
    {
        var client = Substitute.For<IApiClient>();
        client.AskAsync(Arg.Any<AiAskRequest>(), Arg.Any<CancellationToken>())
            .Returns(
                AnswerWith(("a", "A", 1m), ("b", "B", 2m)),
                AnswerWith(("c", "C", 3m)));

        var vm = CreateVm(client);
        vm.Question = "first";
        await vm.AskCommand.ExecuteAsync(null);
        vm.Citations.Should().HaveCount(2);

        vm.Question = "second";
        await vm.AskCommand.ExecuteAsync(null);

        vm.Citations.Should().ContainSingle().Which.SourceLabel.Should().Be("C");
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "Session expired — please sign in again.")]
    [InlineData(HttpStatusCode.Forbidden, "Your account is not allowed to use AI Ask.")]
    [InlineData(HttpStatusCode.BadRequest, "The question is empty or too long.")]
    [InlineData(HttpStatusCode.UnprocessableEntity, "The AI response could not be verified — please try a different question.")]
    [InlineData(HttpStatusCode.TooManyRequests, "You've hit the AI rate limit — try again in a moment.")]
    [InlineData(HttpStatusCode.InternalServerError, "The AI service is unavailable — see logs.")]
    public async Task AskCommand_MapsApiStatusCode_ToErrorMessage(HttpStatusCode status, string expected)
    {
        var client = Substitute.For<IApiClient>();
        client.AskAsync(Arg.Any<AiAskRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiClientException("api failed", status));

        var vm = CreateVm(client);
        vm.Question = "anything";

        await vm.AskCommand.ExecuteAsync(null);

        vm.HasError.Should().BeTrue();
        vm.ErrorMessage.Should().Be(expected);
        vm.IsBusy.Should().BeFalse();
        vm.HasAnswer.Should().BeFalse();
    }

    [Fact]
    public async Task AskCommand_UnexpectedException_SurfacesGenericError()
    {
        var client = Substitute.For<IApiClient>();
        client.AskAsync(Arg.Any<AiAskRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("boom"));

        var vm = CreateVm(client);
        vm.Question = "anything";

        await vm.AskCommand.ExecuteAsync(null);

        vm.HasError.Should().BeTrue();
        vm.ErrorMessage.Should().Be("Could not reach the AI service — see logs.");
    }

    [Fact]
    public async Task AskCommand_OperationCanceled_LandsInEmptyState()
    {
        var client = Substitute.For<IApiClient>();
        client.AskAsync(Arg.Any<AiAskRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new OperationCanceledException());

        var vm = CreateVm(client);
        vm.Question = "anything";

        await vm.AskCommand.ExecuteAsync(null);

        // Cancellation is not an error and not a successful answer — the VM
        // lands in the same empty/idle state that submission-start cleared to.
        vm.HasError.Should().BeFalse();
        vm.ErrorMessage.Should().BeEmpty();
        vm.HasAnswer.Should().BeFalse();
        vm.HasCitations.Should().BeFalse();
        vm.Answer.Should().BeEmpty();
        vm.Citations.Should().BeEmpty();
        vm.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task AskCommand_FailureAfterSuccessfulAnswer_ClearsPreviousAnswer()
    {
        // A failed submission must not leave the *previous* question's answer
        // visible next to a new error banner — that's a misleading-info bug.
        var client = Substitute.For<IApiClient>();
        client.AskAsync(Arg.Any<AiAskRequest>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => AnswerWith(("a", "A", 1m)),
                _ => throw new ApiClientException("server down", System.Net.HttpStatusCode.InternalServerError));

        var vm = CreateVm(client);
        vm.Question = "first";
        await vm.AskCommand.ExecuteAsync(null);
        vm.HasAnswer.Should().BeTrue();
        vm.HasCitations.Should().BeTrue();

        vm.Question = "second";
        await vm.AskCommand.ExecuteAsync(null);

        vm.HasError.Should().BeTrue();
        vm.HasAnswer.Should().BeFalse();
        vm.HasCitations.Should().BeFalse();
        vm.Answer.Should().BeEmpty();
        vm.EchoedQuestion.Should().BeEmpty();
        vm.Citations.Should().BeEmpty();
    }

    [Fact]
    public async Task AskCommand_ClearsErrorState_OnSuccessfulRetry()
    {
        var client = Substitute.For<IApiClient>();
        client.AskAsync(Arg.Any<AiAskRequest>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => throw new ApiClientException("rate limited", HttpStatusCode.TooManyRequests),
                _ => AnswerWith());

        var vm = CreateVm(client);
        vm.Question = "anything";
        await vm.AskCommand.ExecuteAsync(null);
        vm.HasError.Should().BeTrue();

        await vm.AskCommand.ExecuteAsync(null);

        vm.HasError.Should().BeFalse();
        vm.ErrorMessage.Should().BeEmpty();
        vm.HasAnswer.Should().BeTrue();
    }

    [Fact]
    public void ShowEmptyState_IsTrue_BeforeFirstQuestion()
    {
        CreateVm(Substitute.For<IApiClient>()).ShowEmptyState.Should().BeTrue();
    }

    [Fact]
    public async Task ShowEmptyState_IsFalse_OnceAnswered()
    {
        var client = Substitute.For<IApiClient>();
        client.AskAsync(Arg.Any<AiAskRequest>(), Arg.Any<CancellationToken>())
            .Returns(AnswerWith());
        var vm = CreateVm(client);
        vm.Question = "What is my net worth?";

        await vm.AskCommand.ExecuteAsync(null);

        vm.ShowEmptyState.Should().BeFalse();
    }

    [Fact]
    public async Task ShowEmptyState_IsFalse_WhenAskFails()
    {
        var client = Substitute.For<IApiClient>();
        client.AskAsync(Arg.Any<AiAskRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiClientException("api failed", HttpStatusCode.InternalServerError));
        var vm = CreateVm(client);
        vm.Question = "anything";

        await vm.AskCommand.ExecuteAsync(null);

        vm.ShowEmptyState.Should().BeFalse();
    }
}
