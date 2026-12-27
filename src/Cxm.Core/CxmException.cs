namespace Cxm.Core;

/// <summary>An expected failure whose message can be shown to the user as is. Never put tokens in it.</summary>
public sealed class CxmException(string userMessage) : Exception(userMessage);
