-- Pre-tagging (#127): a tag Yeetle applied on its own, before the user saw the clip. It shows as
-- automatic in a session; committing the session confirms it (back to 0).
ALTER TABLE ClipTags ADD COLUMN Auto INTEGER NOT NULL DEFAULT 0;

-- A clip already looked at for pre-tagging, found something or not: it is not looked at again.
-- Clips from before are New ones the pre-tagger may still help with, so they start at 0.
ALTER TABLE Clips ADD COLUMN PreTagChecked INTEGER NOT NULL DEFAULT 0;
