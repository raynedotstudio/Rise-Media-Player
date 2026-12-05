using System;

namespace Rise.GitHub;

// Implemented by the GitHub extension. Supplies the links the app opens for feedback.
public interface IGitHubProvider
{
    Uri FeedbackUri { get; }
}
