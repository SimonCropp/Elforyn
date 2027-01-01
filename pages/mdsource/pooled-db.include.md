Mark test methods with `[PooledDb]` to lease a database from a fixed pool instead of creating one per test. The pool is built once from the template. Each test leases a database for its duration and writes inside a transaction, which is rolled back at the end so the next test sees the template state again.

`[PooledDb]` can also be applied to a test class, or to the assembly with `[assembly: PooledDb]`. The nearest attribute wins: a method attribute overrides a class attribute, which overrides an assembly attribute. Mark a test method or class with `[NewDb]` to opt it out and create a database per test. Applying more than one of `[PooledDb]`, `[SharedDb]`, `[NewDb]` and `[NoDb]` to the same method, class, or assembly throws.

Pool size is `ElforynSettings.PoolSize`, configurable via the `Elforyn_PoolSize` environment variable and defaulting to `Environment.ProcessorCount`. It bounds how many pooled tests run concurrently, since a database is leased to one test at a time. Set it to `1` to serialise pooled tests onto a single database.

If a test commits, the database is created again from the template before another test leases it, so the next test does not see what was committed. That costs as much as a database per test. After a test has committed or rolled back it can still read, but not write.

Not suited to every test:

 * Tests that need their changes committed, or that read or write through a second connection. Another connection can not see what the test has written, and is read-only.
 * Tests that assert on generated keys. PostgreSQL does not roll back a sequence, so the values depend on which tests used the database before.
 * Tests that assert on a timeline of changes. `now()` returns the time the transaction started, so it gives the same value for the whole test.
 * Tests that continue after raw SQL has failed. PostgreSQL rejects every later command in the transaction. A failed `SaveChanges` is fine, since EF rolls back to a savepoint.
 * On failure the database cannot be inspected, since the transaction is rolled back. When debugging, temporarily remove the attribute, or mark the test `[NewDb]` if the attribute is on its class or assembly.

Those tests should be left to create a database per test, marked `[NewDb]` if `[PooledDb]` is applied to their class or assembly.
