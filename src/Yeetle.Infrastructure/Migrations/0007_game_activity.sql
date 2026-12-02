-- Pre-tagging (#127): when each known game ran, noted while Yeetle runs, so a clip scanned later is
-- matched with what was being played when it was recorded. Only games, never other programs; kept
-- for a month.
CREATE TABLE GameActivity (
    Id         INTEGER PRIMARY KEY,
    Game       TEXT NOT NULL,
    StartedAt  TEXT NOT NULL,
    LastSeenAt TEXT NOT NULL
);

CREATE INDEX IX_GameActivity_LastSeenAt ON GameActivity (LastSeenAt);
