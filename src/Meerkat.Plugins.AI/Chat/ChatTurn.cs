namespace Meerkat.Plugins.AI.Chat;

public enum ChatRole
{
    User,
    Assistant,
}

/// <summary>One thing said in a conversation, by the user or by the model.</summary>
public sealed record ChatTurn(ChatRole Role, string Text);
