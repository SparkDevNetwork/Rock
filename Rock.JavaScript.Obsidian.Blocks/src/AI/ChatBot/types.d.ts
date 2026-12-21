export type ChatBotConfigurationBag = {
    error?: string | null;

    sessionIdKey?: string | null;

    sessions?: ChatSessionBag[] | null;

    messages?: ChatMessageBag[] | null;

    anchors?: ChatAnchorBag[] | null;

    isDebugAllowed: boolean;

    isDockedMode: boolean;

    /**
     * The only paths on this site that a message may link to. When this has
     * no value, every link is allowed. When it is empty, none is.
     */
    allowedLinkPaths?: string[] | null;
};

export type ChatSessionBag = {
    idKey?: string | null;

    name?: string | null;

    lastMessageDateTime?: string | null;
};

export type SendMessageRequestBag = {
    message?: string | null;

    sessionIdKey: string;

    isDebugEnabled: boolean;
};

export type SendMessageResponseBag = {
    message?: ChatMessageBag | null;

    tool?: string | null;

    logs?: ChatLogBag[] | null;

    errorMessage?: string | null;
};

export type ChatMessageBag = {
    duration: number;

    role: AuthorRole;

    message?: string | null;

    tokenCount: number;

    consumedTokenCount: number;
};

export type ExtendedChatMessageBag = ChatMessageBag & {
    logs?: ChatLogBag[] | null;

    tool?: string | null;
};

export type ChatLogBag = {
    category?: string | null;

    logLevel: number;

    logLevelName?: string | null;

    message?: string | null;

    timestamp: number;
};

export type ChatAnchorBag = {
    id: number;

    entityTypeId: number;

    entityTypeName?: string | null;

    name?: string | null;
};

export type ToolCall = {
    name: string;

    args: string;

    result: string;

    error: string;

    duration: string;
};

export type SessionState = {
    content: string;
    width: string;
    top: string;
    scrollTop: number;
};
