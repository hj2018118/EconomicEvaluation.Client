using System;

namespace EconomicEvaluation.Client.ViewModels;

public sealed class MathChatPageViewModel
{
    public ChatViewModel Chat { get; }
    public ChatTableViewModel Table { get; }

    public MathChatPageViewModel(ChatViewModel chat, ChatTableViewModel table)
    {
        Chat = chat ?? throw new ArgumentNullException(nameof(chat));
        Table = table ?? throw new ArgumentNullException(nameof(table));
    }
}

