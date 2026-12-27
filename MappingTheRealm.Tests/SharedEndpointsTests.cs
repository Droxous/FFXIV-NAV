using MappingTheRealm.Runtime;
using Xunit;

namespace MappingTheRealm.Tests;

public class SharedEndpointsTests
{
    private readonly SharedEndpoints endpoints = new();
    private string? answers;

    private Action Add() => endpoints.Add(() => answers = "fork", () => answers = null);

    /// <summary>What happens each time the plugins change.</summary>
    private void Changed(bool originalRuns)
    {
        if (endpoints.Observe(originalRuns)) endpoints.Renew();
    }

    [Fact]
    public void Answers_again_once_the_original_is_gone()
    {
        Add();
        answers = "original";
        Changed(true);
        Changed(true);
        Assert.Equal("original", answers);

        answers = null;
        Changed(false);
        Assert.Equal("fork", answers);
    }

    [Fact]
    public void Other_plugins_coming_and_going_change_nothing()
    {
        Add();
        answers = "other";
        Changed(false);
        Changed(false);
        Assert.Equal("other", answers);
    }

    [Fact]
    public void Does_not_answer_after_its_own_end()
    {
        var remove = Add();
        remove();
        Changed(true);
        Changed(false);
        Assert.Null(answers);
        Assert.Equal(0, endpoints.Count);
    }
}
