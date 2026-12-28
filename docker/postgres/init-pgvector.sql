-- Enable pgvector extension automatically on first PostgreSQL 17 container initialization
CREATE EXTENSION IF NOT EXISTS vector;
