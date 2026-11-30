-- "Rename files to" in the Tag Manager (#69 review): what a tag writes in renamed filenames, e.g.
-- WD for Wardogs. Null writes the tag's name, as before.
ALTER TABLE Nodes ADD COLUMN FileName TEXT;
