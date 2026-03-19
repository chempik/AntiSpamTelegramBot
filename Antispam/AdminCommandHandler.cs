using Microsoft.Extensions.Caching.Hybrid;
using Telegram.Bot;
using Telegram.Bot.Types;

namespace Antispum;

internal class AdminCommandHandler
{
    private readonly ITelegramBotClient _bot;
    private readonly UserManager _userManager;
    private readonly BadMessageManager _badMessageManager;
    private readonly SpamHamClassifier _classifier;
    private readonly Config _config;
    private readonly AiChecks _aiChecks;
    private readonly RecentMessagesStorage _recentMessagesStorage;
    private readonly HybridCache _hybridCache;
    private readonly SpamDeduplicationCache _spamDeduplicationCache;
    private readonly ILogger<AdminCommandHandler> _logger;
    private User? _me;

    public AdminCommandHandler(
        ITelegramBotClient bot,
        UserManager userManager,
        BadMessageManager badMessageManager,
        SpamHamClassifier classifier,
        Config config,
        AiChecks aiChecks,
        RecentMessagesStorage recentMessagesStorage,
        HybridCache hybridCache,
        SpamDeduplicationCache spamDeduplicationCache,
        ILogger<AdminCommandHandler> logger
    )
    {
        _bot = bot;
        _userManager = userManager;
        _badMessageManager = badMessageManager;
        _classifier = classifier;
        _config = config;
        _aiChecks = aiChecks;
        _recentMessagesStorage = recentMessagesStorage;
        _hybridCache = hybridCache;
        _spamDeduplicationCache = spamDeduplicationCache;
        _logger = logger;
    }

    public async Task HandleAdminCallback(string cbData, CallbackQuery cb)
    {
        var chat = cb.Message?.Chat.Id;
        var admChat = chat ?? _config.AdminChatId;
        var split = cbData.Split('_').ToList();
        if (split.Count > 1)
            switch (split[0])
            {
                case "approve":
                    if (!long.TryParse(split[1], out var approveUserId))
                        return;
                    _logger.LogDebug(
                        "Approve callback: userId={UserId}, splitCount={SplitCount}, parts=[{Parts}]",
                        approveUserId,
                        split.Count,
                        string.Join(", ", split)
                    );
                    await _userManager.Approve(approveUserId);
                    var msgText = $"{Utils.FullName(cb.From)} added the user to the trusted list";

                    if (split.Count > 3 && split[2] == "restore")
                    {
                        var restoreKey = $"{split[2]}_{split[3]}";
                        _logger.LogDebug("Attempting to restore message with key: {RestoreKey}", restoreKey);
                        var deletedInfo = await _hybridCache.GetOrCreateAsync<DeletedMessageInfo?>(
                            restoreKey,
                            _ => ValueTask.FromResult<DeletedMessageInfo?>(null),
                            cancellationToken: default
                        );
                        if (deletedInfo != null)
                        {
                            _logger.LogDebug(
                                "Found deletedInfo for key {RestoreKey}, chatId={ChatId}, text length={TextLength}",
                                restoreKey,
                                deletedInfo.ChatId,
                                (deletedInfo.Text ?? deletedInfo.Caption)?.Length ?? 0
                            );
                            if (deletedInfo.Reason == DeletionReason.UserProfile)
                                await _aiChecks.MarkUserOkay(approveUserId);
                            if (await RestoreMessage(deletedInfo, cb.Message, admChat))
                                msgText += "and restored the message";
                        }
                        else
                        {
                            _logger.LogWarning("deletedInfo not found in cache for key {RestoreKey}", restoreKey);
                        }
                    }
                    else if (split.Count > 2)
                    {
                        _logger.LogDebug(
                            "Not restoring: splitCount={SplitCount}, split[2]='{Split2}'",
                            split.Count,
                            split.Count > 2 ? split[2] : "N/A"
                        );
                    }

                    await _bot.SendMessage(admChat, msgText, replyParameters: cb.Message?.MessageId);
                    break;
                case "attOk":
                    if (!long.TryParse(split[1], out var attOkUserId))
                        return;
                    await _aiChecks.MarkUserOkay(attOkUserId);

                    var attOkMsgText =
                        $"{Utils.FullName(cb.From)}Added a user to the list of those whose profile is not on the blacklist (but the TEXTS of their messages are still being checked)";
                    if (split.Count > 3 && split[2] == "restore")
                    {
                        var restoreKey = $"{split[2]}_{split[3]}";
                        var deletedInfo = await _hybridCache.GetOrCreateAsync<DeletedMessageInfo?>(
                            restoreKey,
                            _ => ValueTask.FromResult<DeletedMessageInfo?>(null),
                            cancellationToken: default
                        );
                        if (deletedInfo != null)
                        {
                            if (await RestoreMessage(deletedInfo, cb.Message, admChat))
                                attOkMsgText += " and restored the message";
                        }
                    }

                    await _bot.SendMessage(admChat, attOkMsgText, replyParameters: cb.Message?.MessageId);
                    break;
                case "ban":
                    {
                        if (split.Count < 3 || !long.TryParse(split[1], out var chatId) || !long.TryParse(split[2], out var userId))
                            return;
                        try
                        {
                            _logger.LogDebug("Someone pressed button to ban chat {ChatId} user {UserId}", chatId, userId);
                            await _bot.BanChatMember(chatId, userId);
                            await _bot.SendMessage(
                                admChat,
                                $"{Utils.FullName(cb.From)} banned, message added to auto-ban list",
                                replyParameters: cb.Message?.MessageId
                            );
                        }
                        catch (Exception e)
                        {
                            _logger.LogWarning(e, "Unable to ban");
                            await _bot.SendMessage(
                                admChat,
                                $"I can't ban you. Don't have enough power? Go and ban me manually.",
                                replyParameters: cb.Message?.MessageId
                            );
                        }
                        await DeleteAllRecentFrom(chatId, userId);
                    }
                    break;
                case "banNoMark":
                    {
                        if (
                            split.Count < 3
                            || !long.TryParse(split[1], out var chatIdNoMark)
                            || !long.TryParse(split[2], out var userIdNoMark)
                        )
                            return;
                        try
                        {
                            _logger.LogDebug(
                                "Someone pressed button to ban (no mark) chat {ChatId} user {UserId}",
                                chatIdNoMark,
                                userIdNoMark
                            );
                            await _bot.BanChatMember(chatIdNoMark, userIdNoMark);
                            await _bot.SendMessage(admChat, $"{Utils.FullName(cb.From)} ban", replyParameters: cb.Message?.MessageId);
                        }
                        catch (Exception e)
                        {
                            _logger.LogWarning(e, "Unable to ban");
                            await _bot.SendMessage(
                                admChat,
                                $"I can't ban you. Don't have enough power? Go and ban me manually.",
                                replyParameters: cb.Message?.MessageId
                            );
                        }
                        await DeleteAllRecentFrom(chatIdNoMark, userIdNoMark);
                    }
                    break;
                case "banchan":
                    {
                        if (split.Count < 3 || !long.TryParse(split[1], out var chatId) || !long.TryParse(split[2], out var fromChannelId))
                            return;
                        try
                        {
                            _logger.LogDebug("Someone pressed button to ban chat {ChatId} chan {ChannelId}", chatId, fromChannelId);
                            await _bot.BanChatSenderChat(chatId, fromChannelId);
                            await _bot.SendMessage(
                                admChat,
                                $"{Utils.FullName(cb.From)} banned, message added to auto-ban list",
                                replyParameters: cb.Message?.MessageId
                            );
                        }
                        catch (Exception e)
                        {
                            _logger.LogWarning(e, "Unable to ban");
                            await _bot.SendMessage(
                                admChat,
                                $"I can't ban you. Don't have enough power? Go and ban me manually.",
                                replyParameters: cb.Message?.MessageId
                            );
                        }
                        await DeleteAllRecentFrom(chatId, fromChannelId);
                    }
                    break;
                case "restore":
                    {
                        if (split.Count < 2)
                            return;
                        var restoreKey = cbData;
                        var deletedInfo = await _hybridCache.GetOrCreateAsync<DeletedMessageInfo?>(
                            restoreKey,
                            _ => ValueTask.FromResult<DeletedMessageInfo?>(null),
                            cancellationToken: default
                        );
                        if (deletedInfo == null)
                        {
                            await _bot.SendMessage(
                                admChat,
                                "Can't recover: message information not found (possibly expired)",
                                replyParameters: cb.Message?.MessageId
                            );
                            return;
                        }

                        if (await RestoreMessage(deletedInfo, cb.Message, admChat))
                        {
                            await _bot.SendMessage(
                                admChat,
                                $"{Utils.FullName(cb.From)} restored the message",
                                replyParameters: cb.Message?.MessageId
                            );
                        }
                    }
                    break;
            }

        var msg = cb.Message;
        if (msg != null)
            await _bot.EditMessageReplyMarkup(msg.Chat.Id, msg.MessageId);
    }

    private async Task DeleteAllRecentFrom(long chatId, long fromChannelId)
    {
        var recent = _recentMessagesStorage.Get(fromChannelId, chatId);
        foreach (var message in recent)
        {
            var text = message?.Caption ?? message?.Text;
            if (!string.IsNullOrWhiteSpace(text))
            {
                await _badMessageManager.MarkAsBad(text);
                _spamDeduplicationCache.Remove(text);
            }
        }
        try
        {
            await _bot.DeleteMessages(chatId, recent.Select(x => x.MessageId));
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Cannot delete messages in ban admin callback");
        }
    }

    public async Task AdminChatMessage(Message message)
    {
        // TODO: this is not ideal, share getter with MessageProcessor
        _me ??= await _bot.GetMe();
        if (message.Text != null && message.Text.StartsWith("/unban", StringComparison.Ordinal))
        {
            var split = message.Text.Split(' ');
            if (split.Length > 1 && long.TryParse(split[1], out var userId))
            {
                await _userManager.Unban(userId);
                await _bot.SendMessage(message.Chat.Id, $"Unbanned user {userId}", replyParameters: message);
                return;
            }
        }

        if (message is { ReplyToMessage: { } replyToMessage, Text: "/spam" or "/ham" or "/check" })
        {
            if (replyToMessage.From?.Id == _me.Id && replyToMessage.ForwardDate == null)
            {
                await _bot.SendMessage(
                    message.Chat.Id,
                    "It looks like you missed the target and reposted a bot's message, not a forward.",
                    replyParameters: replyToMessage
                );
                return;
            }
            var text = replyToMessage.Text ?? replyToMessage.Caption;

            if (replyToMessage.Quote?.Text != null)
                text = $"{replyToMessage.Quote.Text} {text}";

            if (!string.IsNullOrWhiteSpace(text))
            {
                switch (message.Text)
                {
                    case "/check":
                    {
                        var emojis = SimpleFilters.TooManyEmojis(text);
                        var normalized = TextProcessor.NormalizeText(text);
                        var lookalike = SimpleFilters.FindAllWordsWithLookalikeSymbolsInNormalizedText(normalized);
                        var hasStopWords = SimpleFilters.HasStopWords(normalized);
                        var (spam, score) = await _classifier.IsSpam(normalized);
                        var lookAlikeMsg = lookalike.Count == 0 ? "отсутствуют" : string.Join(", ", lookalike);
                        var msg =
                           $"Result:{Environment.NewLine}"
                            + $"Lots of emoji: {emojis}{Environment.NewLine}"
                            + $"Stop words found: {hasStopWords}{Environment.NewLine}"
                            + $"Masking words: {lookAlikeMsg}{Environment.NewLine}"
                            + $"ML classifier: spam {spam}, score {score}{Environment.NewLine}{Environment.NewLine}"
                            + $"If simple filters worked, then there is no need to add it to the dataset.{Environment.NewLine}"
                            + $"Normalized text: {normalized}";
                            await _bot.SendMessage(message.Chat.Id, msg);
                        break;
                    }
                    case "/spam":
                        await _classifier.AddSpam(text);
                        await _badMessageManager.MarkAsBad(text);
                        await _bot.SendMessage(
                            message.Chat.Id,
                            "The message has been added as an example of spam to the dataset, as well as to the auto-ban list.",
                            replyParameters: replyToMessage
                        );
                        break;
                    case "/ham":
                        await _classifier.AddHam(text);
                        await _bot.SendMessage(
                            message.Chat.Id,
                            "The message was added as an example of non-spam in the dataset.",
                            replyParameters: replyToMessage
                        );
                        break;
                }
            }
        }
    }

    private async Task<bool> RestoreMessage(DeletedMessageInfo deletedInfo, Message? adminMessageForReply, long admChat)
    {
        _logger.LogDebug(
            "RestoreMessage called: chatId={ChatId}, userId={UserId}, hasPhoto={HasPhoto}, hasVideo={HasVideo}",
            deletedInfo.ChatId,
            deletedInfo.UserId,
            !string.IsNullOrWhiteSpace(deletedInfo.PhotoFileId),
            !string.IsNullOrWhiteSpace(deletedInfo.VideoFileId)
        );
        try
        {
            var username = string.IsNullOrWhiteSpace(deletedInfo.Username) ? "" : $"@{deletedInfo.Username}";
            var parts = new[] { deletedInfo.UserFirstName, deletedInfo.UserLastName, username };
            var full = string.Join(" ", parts.Where(x => !string.IsNullOrWhiteSpace(x))).Trim();
            var restoredText =
                $"Antispam mistakenly deleted a message from {full}:{Environment.NewLine}{deletedInfo.Text ?? deletedInfo.Caption ?? "[media without text]"}";

            if (!string.IsNullOrWhiteSpace(deletedInfo.PhotoFileId))
            {
                await _bot.SendPhoto(
                    deletedInfo.ChatId,
                    new InputFileId(deletedInfo.PhotoFileId),
                    caption: restoredText,
                    replyParameters: deletedInfo.ReplyToMessageId.HasValue
                        ? new ReplyParameters { MessageId = deletedInfo.ReplyToMessageId.Value }
                        : null
                );
            }
            else if (!string.IsNullOrWhiteSpace(deletedInfo.VideoFileId))
            {
                await _bot.SendVideo(
                    deletedInfo.ChatId,
                    new InputFileId(deletedInfo.VideoFileId),
                    caption: restoredText,
                    replyParameters: deletedInfo.ReplyToMessageId.HasValue
                        ? new ReplyParameters { MessageId = deletedInfo.ReplyToMessageId.Value }
                        : null
                );
            }
            else
            {
                await _bot.SendMessage(
                    deletedInfo.ChatId,
                    restoredText,
                    replyParameters: deletedInfo.ReplyToMessageId.HasValue
                        ? new ReplyParameters { MessageId = deletedInfo.ReplyToMessageId.Value }
                        : null
                );
            }
            return true;
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Unable to restore message");
            await _bot.SendMessage(
                admChat,
                $"I can't recover the message.: {e.Message}",
                replyParameters: adminMessageForReply?.MessageId
            );
            return false;
        }
    }
}
