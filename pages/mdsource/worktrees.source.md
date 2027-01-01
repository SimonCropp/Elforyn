# Git worktrees

The databases of a PgInstance are named after the DbContext and the test project, and are on a server that every checkout on a machine usually shares. Two checkouts of one repository would therefore use the same databases. The one that starts last would rebuild the template, and replace databases, while the other was using them.

So when the tests are run from a [linked git worktree](https://git-scm.com/docs/git-worktree), a suffix of `_wt_` and eight hexadecimal characters is added to the name. The characters are a hash of the path of the worktree. Each worktree has databases of its own, and the same tests can be run in several worktrees at once.

| Run from | Template database |
| --- | --- |
| Main checkout | `elforyn_mydbcontext` |
| Linked worktree | `elforyn_mydbcontext_wt_1a2b3c4d` |

This also applies to a name that is passed explicitly with the `storage` parameter of the `PgInstance` constructor.

PostgreSQL limits a name to 63 bytes. A longer one is cut off, and ends with a hash of the full name instead, so it is still different for each worktree.


## How a worktree is found

By looking for `.git` in the directory the tests are run from (`AppContext.BaseDirectory`), and then in each of its parents. Names are left as they are:

 * In the main checkout of a repository, and in a submodule of it.
 * On a build server that clones the repository.
 * Where the output directory is outside the worktree.

Two full clones of one repository use the same names. To run the tests of both at once, give each a `storage` of its own, or a server of its own.


## Deleted worktrees

When a PgInstance starts, it drops the databases of worktrees that no longer exist. This is done in the background once the template is ready, so tests do not wait for it. Anything that is not dropped before the process ends is left for the next run.

To make this possible, the path of the worktree and the name of the machine are stored with the timestamp in the comment of the template database. Databases are only dropped when:

 * The worktree is from the same machine, since a server can be shared by several.
 * The `.git` file of the worktree is gone. A path that can not be read, or is on a drive that is not there, is not taken as deleted.


## Connection limit

Worktrees share the connection limit of the server, which is [100 by default](https://www.postgresql.org/docs/current/runtime-config-connection.html#GUC-MAX-CONNECTIONS). If running tests in several worktrees at once fails with `too many clients already`, raise `max_connections`, or run fewer tests in parallel.
