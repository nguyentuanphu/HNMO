# Banned Words Filter

The **Banned Words Filter** plug-in (`BannedWordsPlugIn`) lets hosts filter or block restricted English and Vietnamese words in chat messages and character/guild names from `/banned-words`.

## Key Options

- **Enable Banned Words Filter**: ON by default on fresh installations; existing hosts keep their saved enabled/disabled state on upgrade to 1.0.8.
- **Chat handling**: Choose between **Censor with \*\*\*** (masks matching terms before delivering chat) or **Block message & warn player** (rejects delivery and sends a localized EN/VI chat notice).
- **Scopes & name-only reserved lists**: Independently toggle chat filtering (normal, whisper, party, guild, alliance, gens, `/post`, `/world`), character/account name creation filtering, and guild name creation filtering. Profanity lists filter both chat and names, whereas the dedicated **Reserved English/Vietnamese name terms** apply strictly to account, character, and guild names and are never filtered in chat.
- **Ignore Vietnamese diacritics**: Disabled by default so everyday Vietnamese words (`các`, `lớn`, `đi`) are not flagged in chat; unaccented slang terms can be listed explicitly in the Vietnamese word list, while name checks fold entries symmetrically.
- **Per-entry match modes**: Configure each entry as **`WholeOrPrefix`** (matches exact word or typed boundary: digit, `_`, or uppercase letter after lowercase — blocking `HostHN`, `DevOne`, `GM01`, `Admin_1` while allowing `Hostel`, `Devon`, `Model`, `MODEL`, `Moody`, `Moodle`, `Hoost`, `Deev`, `Serverus`) or **`Substring`** (matches anywhere with repeated-letter collapse — blocking `MyHnmo`, `heeenryn`, `developper`).
- **Exempt Game Masters**: Allows GMs (`CharacterStatus.GameMaster`) to bypass the filter for moderation notices and admin character creation.
- **Live filter tester**: Test sample chat lines or names directly in `/banned-words` to see both the matched rule and match mode before saving.
