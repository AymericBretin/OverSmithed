using OverSmithed.UI;

namespace OverSmithed.Networking
{
    /// <summary>
    /// The messages of the menus and of the session (refusals, disconnections, menu statuses), each with its key in
    /// the locale files. They travel and are stored in English (a refusal reaches the client as the host's
    /// DisconnectReason, in English); each machine shows them in its own menu language with <see cref="Localize"/>.
    /// Always build a message from these constants, so the English text and its key can never drift apart.
    /// </summary>
    public static class SessionMessages
    {
        public readonly struct Message
        {
            public readonly string Key;
            private readonly string _template;
            private readonly object _argument;

            /// <param name="template">English text; "{0}" is replaced by <paramref name="argument"/> if given.</param>
            public Message(string key, string template, object argument = null)
            {
                Key = key;
                _template = template;
                _argument = argument;
            }

            /// <summary>The English text, as it is sent and stored.</summary>
            public string English => Format(_template);

            /// <summary>The message in the menu language of this machine.</summary>
            public string Localized => Format(MenuLanguage.Text(Key, _template));

            private string Format(string text) => _argument == null ? text : string.Format(text, _argument);
        }

        // Menu statuses (this machine only).
        public static readonly Message Starting = new("menu.status.starting", "Starting...");
        public static readonly Message LocalFailed = new("menu.status.localFailed", "Could not start the local game.");
        public static readonly Message Hosting = new("menu.status.hosting", "Creating the online game...");
        public static readonly Message Joining = new("menu.status.joining", "Joining the game...");
        public static readonly Message AlreadyRunning = new("menu.status.alreadyRunning", "A game is already running.");
        public static readonly Message HostFailed =
            new("menu.status.hostFailed", "Could not create the online game. Check your connection.");
        public static readonly Message EnterCode = new("menu.status.enterCode", "Enter the game code.");
        public static readonly Message NoGame = new("menu.status.noGame", "No game found with this code.");
        public static readonly Message JoinFailed =
            new("menu.status.joinFailed", "Could not join: the game is full, already started, or the code is wrong.");

        // Disconnections and refusals (may come from the host).
        public static readonly Message HostClosed = new("menu.status.hostClosed", "The host closed the game.");
        public static readonly Message ConnectionLost =
            new("menu.status.connectionLost", "The connection to the host was lost.");
        public static readonly Message NetworkStopped = new("menu.status.networkStopped", "The network stopped.");
        public static readonly Message AlreadyStarted =
            new("menu.status.alreadyStarted", "The game has already started.");
        public static readonly Message Full = new("menu.status.full", "The game is full.");
        public static readonly Message FullPlayers =
            new("lobby.notice.full", "The game is full ({0} players).", NetworkConstants.MaxPlayers);
        public static readonly Message OnePlayerPerComputer =
            new("lobby.notice.onePerDevice", "Online games: one player per computer.");

        private static readonly Message[] All =
        {
            Starting, LocalFailed, Hosting, Joining, AlreadyRunning, HostFailed, EnterCode, NoGame, JoinFailed,
            HostClosed, ConnectionLost, NetworkStopped, AlreadyStarted, Full, FullPlayers, OnePlayerPerComputer,
        };

        /// <summary>
        /// A message received as English text (from the host or from a session call) in the menu language of this
        /// machine. Unknown text (a Unity Services error...) is shown as it is.
        /// </summary>
        public static string Localize(string english)
        {
            if (string.IsNullOrEmpty(english))
            {
                return english ?? string.Empty;
            }
            foreach (var message in All)
            {
                if (message.English == english)
                {
                    return message.Localized;
                }
            }
            return english;
        }
    }
}
