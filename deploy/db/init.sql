-- Runs once, when the PostgreSQL container starts with an empty data directory
-- (mounted into /docker-entrypoint-initdb.d/). Executed as POSTGRES_USER in POSTGRES_DB.

CREATE TABLE greetings (
    api     text PRIMARY KEY,   -- 'public' | 'private'
    message text NOT NULL
);

INSERT INTO greetings (api, message) VALUES
    ('public',  'Hello World from PostgreSQL (PublicApi)'),
    ('private', 'Hello World from PostgreSQL (PrivateApi)');
