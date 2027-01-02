-- このファイルは自動で作られる。手で書き換えない。
-- EF Core のモデル（Server/Frost.Core）から作った、すべてのテーブルスキーマ。
-- 書き直し方は docs/database.md を見る。

CREATE TABLE users (
    id uuid NOT NULL,
    user_name character varying(20) NOT NULL,
    normalized_user_name character varying(20) NOT NULL,
    email character varying(254) NOT NULL,
    normalized_email character varying(254) NOT NULL,
    email_confirmed boolean NOT NULL,
    password_hash character varying(200) NOT NULL,
    display_name character varying(32),
    bio character varying(500),
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_users PRIMARY KEY (id)
);


CREATE TABLE email_confirmations (
    id uuid NOT NULL,
    user_id uuid NOT NULL,
    token_hash bytea NOT NULL,
    created_at timestamp with time zone NOT NULL,
    expires_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_email_confirmations PRIMARY KEY (id),
    CONSTRAINT fk_email_confirmations_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE RESTRICT
);


CREATE TABLE login_lockouts (
    user_id uuid NOT NULL,
    failed_count integer NOT NULL,
    lockout_end timestamp with time zone,
    CONSTRAINT pk_login_lockouts PRIMARY KEY (user_id),
    CONSTRAINT fk_login_lockouts_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE RESTRICT
);


CREATE TABLE sessions (
    id uuid NOT NULL,
    user_id uuid NOT NULL,
    token_hash bytea NOT NULL,
    persistent boolean NOT NULL,
    created_at timestamp with time zone NOT NULL,
    expires_at timestamp with time zone NOT NULL,
    refreshed_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_sessions PRIMARY KEY (id),
    CONSTRAINT fk_sessions_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE RESTRICT
);


CREATE UNIQUE INDEX ix_email_confirmations_token_hash ON email_confirmations (token_hash);


CREATE INDEX ix_email_confirmations_user_id ON email_confirmations (user_id);


CREATE UNIQUE INDEX ix_sessions_token_hash ON sessions (token_hash);


CREATE INDEX ix_sessions_user_id ON sessions (user_id);


CREATE UNIQUE INDEX ix_users_normalized_email ON users (normalized_email);


CREATE UNIQUE INDEX ix_users_normalized_user_name ON users (normalized_user_name);
