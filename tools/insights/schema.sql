-- The one table of the collector: totals per day. No row belongs to a person.
CREATE TABLE IF NOT EXISTS counts (
  day TEXT, page TEXT, lang TEXT, source TEXT, event TEXT, n INTEGER NOT NULL,
  PRIMARY KEY(day, page, lang, source, event)
);
