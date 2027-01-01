Mark a test method with `[NoDb]` when it does not touch the database, for example a test that renders a document, formats output, or runs a validator. The test still inherits from `PgTestBase`, so it can live next to related database tests, but no database is built for it.

A test without any attribute gets a new database per test, which is the most expensive mode. So a database-free test in a `PgTestBase` class should be marked `[NoDb]` rather than left unmarked.

In a `[NoDb]` test `Database` and `ArrangeData` are null, so code under test that takes a context it never uses can still be constructed with `ArrangeData`. Accessing `ActData` or `AssertData`, or calling `Reset`, throws.

In a database test, recording resumes on the first access of `ActData`. A `[NoDb]` test has no `ActData`, so recording is resumed when the test starts. Other recorded activity, such as messages sent by the code under test, still appears in the snapshot.

`[NoDb]` can also be applied to a test class. The nearest attribute wins, so a method marked `[PooledDb]`, `[SharedDb]`, or `[NewDb]` in a `[NoDb]` class gets a database.
