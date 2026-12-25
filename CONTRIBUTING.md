# Contributing

You may use AI tools, but you must review and understand every commit and pull request you submit. [AI_POLICY.md](AI_POLICY.md) sets out what that means.

## Reporting a file we handle wrong

A record, package, glTF or Resonite Code file that `read`, `save` or `import-gltf` gets wrong is the most useful report you can send. Open an issue with the **A file we handle wrong** form: it asks for the file, the command with its options, its output, what Resonite shows for the same object, and the versions. Zip the file first, since GitHub refuses `.resonitepackage`, `.brson`, `.rcode` and `.glb` as they are, and link it instead when it is over 25 MB. Issues are public: share only objects you have the right to share.

Without a file, use **Something went wrong** for a problem, **I wish it could do this** for something new you want to make or do in Resonite, and **Question, or not sure if it's a bug** for anything else. None of them needs programming knowledge: only a title and a short description are required.

## Saving something new

1. Find how the engine saves it: the `Save` and `Load` methods of the type in the decompiled engine of the build a profile names. Name that type in a code comment.
2. Write it in `ObjectRecordWriter` or `ValueEncoder`. Until it is written, the writer must refuse it with `ObjectSaveException`, never leave it out.
3. Add a test that reads the saved container back and checks what was written, and an example to `examples/` if the text gains something new to save.
4. A language change belongs in Resonite.Code first; update the submodule after it lands there.

## Code style

- Keep the steps of [ARCHITECTURE.md](ARCHITECTURE.md): check, write the record, encode values, write the container.
- Name things for what they hold or do, so the code explains itself. The default is no comment.
- Write no docstrings: nothing at the top of a file and nothing at the start of a function or class. Command line help goes in the argument parser.
- Add a comment only when it is necessary, for a reason or trap the code cannot show, on one short line. In C#, use `///` only on a public member whose name and signature cannot carry the meaning.
- Do not wrap by hand: a comment, sentence, paragraph or list item is one line.
- When you change code, remove the docstrings and unnecessary comments of that code in the same change.
- Before you add a generic function, look for it here, in Resonite.Assets and in Resonite.Code. Use or extend what exists, and add a missing generic function to the repository it belongs to.
- After writing a test, break the code it covers and check that the test fails.

## Running the tests

```powershell
git submodule update --init
dotnet test dotnet/Resonite.Objects.slnx
```

The engine tests need a Resonite install; set `RESONITE_DIR` when it is not in the Steam default. Without one they report Skipped, so run them on a machine with the engine before calling a change to the writer done.

`python checks/changed_tests.py` runs only the groups whose files changed. It needs nothing outside the repository: the runner is `checks/test_runner.py`, and `CHANGED_TESTS_RUNNER` names another copy of it to run instead.

## Changelog

[CHANGELOG.md](CHANGELOG.md) is written from the commit history by `python checks/changelog.py --write`, never by hand. Each commit on `main` is one line, its subject and short hash, under the newest version tag that contains it, or under Unreleased. So write the subject as the line a reader of the changelog should see: the feature, fix or change itself, at most 60 characters, without a full stop.

A subject starts with its type, `feat`, `fix`, `perf`, `refactor`, `docs`, `test`, `build`, `ci`, `chore` or `revert`, with an optional scope: `feat: Login`, `fix(gltf): Step keys`. It does not name the files edited or how the change was checked, and most commits have no body.

Authors do not touch CHANGELOG.md. Whoever merges into `main` regenerates it after the merge and commits it with the trailer `Changelog: skip`. The Changelog workflow fails on `main` when the file is missing any commit before HEAD.

A trailer at the end of the commit message changes a commit's line:

```text
Changelog: skip
```

leaves the commit out: merges, typo fixes, banner changes. Any other text replaces the subject:

```text
Changelog: Refuse empty files instead of crashing on them
```

A release is one commit and one tag. `python checks/changelog.py --write --release v0.2.0` heads the untagged commits `v0.2.0`; commit that with `Changelog: skip`, then tag the commit `v0.2.0`. The Release workflow checks the changelog at the tag and publishes that section as the GitHub release notes.

`python checks/tests/test_changelog.py` tests the generator, and `python checks/tests/sabotage_changelog.py` shows each test fails when the generator is broken.
