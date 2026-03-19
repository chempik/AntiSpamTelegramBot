## AntiSpum for Telegram

###How it works
Club members with a linked bot are automatically added to the trusted list

On the event "user joined the chat," a simple captcha is issued

If the user is already trusted, all checks are skipped

If the user is in known spammer lists — blocked

If the message contains too many emojis — blocked

If the message contains words that look like Russian but have English letters inside — blocked. This aspect is currently tuned mainly for Russian-speaking chats and may trigger on normal words in other Cyrillic-based languages, but all known cases are covered in tests.

If the message contains stop-words like "earn money online" — blocked

Then the message is cleaned of emojis, punctuation, diacritics, and fed to ML. If ML considers it spam — blocked.

If the user writes several normal messages, they are added to the trusted list — spammers rarely "gain trust" and usually reveal themselves in the first or second message

Automatically, the bot only deletes messages; users are banned manually from the admin panel to reduce false positives

Except for the blacklist. Those are banned immediately, but this can be disabled

If someone in the chat is banned not by the bot, an admin panel notification is sent — the bot may have missed spam, and it should be added to the dataset

##Admin commands
All commands are called by replying to another message:

/spam — adds the message to the spam dataset

/ham — adds the message to the non-spam dataset

/check — runs the message through all checks

##Config
Create an admin chat and note its ID.
Environment variables:

BOT_API: Telegram bot token. Required

DMIN_CHAT: Admin chat ID. Required

BLACKLIST_AUTOBAN_DISABLE: Set to true or 1 to prevent the bot from banning users (not from the Club, not approved, from blacklist) immediately upon joining

LOW_CONFIDENCE_HAM_ENABLE: Set to true or 1 to send non-spam with low confidence scores to the admin chat, useful for chats where spammers constantly test ML robustness

CHANNELS_AUTOBAN_DISABLE: Set to true or 1 to prevent the bot from banning messages sent on behalf of channels (except those linked to the current group)

CHANNELS_EMOJI_DISABLE: Comma-separated list of groups where the simple TooManyEmojis check is skipped

LOOKALIKE_AUTOBAN_DISABLE: Set to true or 1 to prevent the bot from banning messages with words that look like Russian

BUTTON_AUTOBAN_DISABLE: Set to true or 1 to prevent the bot from banning messages containing buttons

HIGH_CONFIDENCE_AUTOBAN_DISABLE: Set to true or 1 to prevent the bot from banning messages where the ML classifier is highly confident about spam

CHANNEL_AUTOBAN_EXCLUSION: Comma-separated list of groups where channels are not banned

###Thanks
https://github.com/umputun/tg-spam/  for some ideas and the initial dataset