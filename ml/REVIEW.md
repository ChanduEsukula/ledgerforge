# Independent ML implementation review

Reviewed 2026-10-29 in `ledgerforge-antigravity`, branch `feat/paysim-fraud-ml`,
HEAD/base `37f6cc782c740ae5304da6593455f775d4d5f09b`.
All ML files were untracked at review entry. No commit, push, merge, rebase,
branch switch, worktree switch, or main-worktree source modification was performed.

1. **Engineering assessment and recommendation**

   The original implementation was a useful offline foundation with substantive
   correctness, security-contract, and scalability defects. After the corrections
   below, **GO for committing the reviewed offline/advisory foundation**.
   **NO-GO for production fraud decisions, untrusted artifact ingestion, or a claim
   that six-million-row training is safe on 16 GB RAM.** Those are unverified and
   outside this implementation's demonstrated capabilities. No financial integration
   is deployed. User approval remains required before any commit action.

2. **Severity findings (original behavior, resolution, residual risk)**

   **Critical:** No confirmed remotely exploitable critical vulnerability or
   accounting-state mutation was found. Arbitrary joblib loading would become a
   critical execution boundary if later exposed to attacker-controlled uploads.

   **High — executable artifacts and path traversal (`predict.py`).** The loader
   treated a co-located, replaceable manifest checksum as verification while using
   its unrestricted artifact path with `joblib.load`. Absolute paths, `../`, or
   escaping symlinks could select arbitrary local pickle data. Metadata checks
   occurred after deserialization, too late to prevent code execution. Corrected:
   explicit `trusted=True` is required, paths must resolve within the artifact
   directory, an independently supplied digest pin is supported, and hashing and
   deserialization use the same byte buffer. This is **not** a sandbox, signature,
   authentication mechanism, or safe loader for untrusted inputs. Directory
   protection and trusted provenance remain mandatory, including against races.

   **High — held-out labels influenced split membership (`splits.py`).** The split
   search discarded boundary pairs based on validation/test class counts, allowing
   future fraud labels to determine which rows were used for training. Corrected:
   freeze boundaries using time and row counts, then fail if either class is absent.
   Added a regression where removing validation fraud formerly moved boundaries.
   Row-count-based offline splitting still observes the dataset's time/volume
   distribution; prospective deployment should freeze date cutoffs in advance.

   **High at PaySim scale — quadratic threshold search (`evaluate.py`).** For every
   distinct score, the original search recomputed a complete confusion matrix over
   validation rows. Corrected to one sort, prefix counts, and vectorized candidate
   lookup: O(n log n). The final generated benchmark selected thresholds for 100,000
   continuous scores in 0.0153 seconds. No absolute timing guarantee is implied.

   **High for full-data laptop runs — unbounded materialization (remaining).**
   Line-by-line CSV reading is not bounded-memory dataset ingestion. All row
   dictionaries remain live while DataFrames are created/copied; split DataFrames,
   feature copies, dense transforms, index sets, model workspaces, and estimators add
   memory. No full six-million-row run was attempted. See item 7.

   **Medium — selected and exported thresholds disagreed (`evaluate.py`).**
   Logistic regression's original validation-selected F1 was 1.0; rounding the
   threshold from 0.6835038060386277 to 0.683504 reduced evaluated validation F1 to
   0.9090909091. Corrected to retain full precision in metadata and predictions.
   Threshold selection no longer clips candidates to [0.01, 0.99], which excluded
   useful operating points for very rare-event scores and saturated HGB scores.
   The original FPR-constrained strategy silently relaxed its constraint when
   infeasible; it now fails explicitly. Review thresholds remain a documented,
   unvalidated heuristic at half the high-risk threshold.

   **Medium — metadata and inference failure handling (`predict.py`).** Original
   behavior silently repaired malformed review thresholds, accepted weak type/schema
   metadata, ignored dependency versions, and could return SCORED with NaN or invalid
   probabilities. Corrected: exact recorded Python/NumPy/pandas/scikit-learn/SciPy/
   joblib versions, supported schema/format versions, binary class order, consistent
   manifest/payload metadata, threshold/type/feature checks, finite normalized binary
   probabilities, and MODEL_ERROR for invalid outputs. `try_load` degrades to an
   unavailable predictor. Candidate model files do not have independent manifests;
   only the primary artifact directory is a supported loading contract.

   **Medium — duplicate/conflicting events and numeric schema gaps (`data.py`,
   `features.py`, `predict.py`).** No duplicate event policy existed; malformed
   exponential/underscore decimal strings could pass CSV validation, floating-point
   relative tolerance admitted fractional cents at large amounts, and in-memory
   validation omitted participant rules. Corrected: reject ambiguous duplicate
   preauth events (step/type/amount/both IDs/both old balances), including conflicting
   labels or outcomes; strict CSV decimal grammar; consistent cent precision,
   participant checks, and bounded integer steps. Duplicate rejection is global,
   even in non-strict CSV mode. Without transaction IDs, legitimate identical rows
   require source investigation. Exact duplicates include step and cannot straddle
   strict temporal splits; this fix chiefly prevents inflated weighting/metrics and
   conflicting supervision. Repeated transactions with changed times are not
   automatically assumed to be duplicates.

   **Medium — incomplete provenance (`train.py`).** Model-version identity omitted
   max_rows, FPR constraint, code, and dependency versions. Corrected to include these
   and validation mode. Version strings remain short identifiers, not cryptographic
   attestations; use the full artifact/input digests for integrity comparisons.

   **Medium — misleading model validation (remaining scope limitation).** The
   240-row fixture has 40 frauds (16.7%), artificially well-separated behavior, and
   only six test frauds/thirty test negatives. A hand-written rule using risky type,
   amount > 2200, and amount/oldbalanceOrg > 0.5 perfectly separates all 240 rows:
   TN=200, FP=0, FN=0, TP=40. This was an independent fixture diagnostic, not a model
   selected for production. The README now makes these limits explicit.

   **Low — configuration and documentation.** The rule baseline ignored
   `include_dest_balance=False`; it now honors it. HGB's default auto early stopping
   would introduce a random internal holdout once training exceeds 10,000 rows;
   disabled to maintain the intended temporal methodology. This internal holdout
   was within training, not direct test leakage. Corrected the claim of identical
   .NET/Python validation: Python intentionally restricts types and C/M prefixes
   more strictly. Fixed classifier mixin order and whitespace. README integration
   latency/parity proposals are now explicitly unverified. `pydantic` is currently
   only used for version reporting and remains an unnecessary dependency. The
   default threshold version label still says `val-f1-v1` with the optional FPR
   strategy; `selection_strategy` carries the actual policy. These low-priority
   dependency/naming cleanups were left outside the minimal defect fixes.

3. **Corrections applied**

   The fixes above are local to `ml/`. Added 57 adversarial/regression cases to the
   original 38 tests, covering numeric corruption, duplicate/conflicting events,
   label-independent boundaries, single-class validation, 1-in-10,000 imbalance,
   exact threshold roundtrips, infeasible FPR constraints, fractional labels, valid
   categories absent from training, untrusted loading, path/symlink escape, malformed
   manifests and payloads, future schema/format versions, dependency incompatibility,
   missing/corrupted artifacts, digest pins, inference input types, broken model
   outputs, no-destination mode, version identity, and test-label independence.
   Moved the trained-artifact fixture into conftest for shared reuse. No new ML
   frameworks, services, infrastructure, migrations, or dependencies were added.

4. **Exact verification**

   - Original: `python3 -m pytest ml/tests -v` — **38 passed, 1 warning, 1.55 s**.
   - Corrected: same command — **95 passed, 1 warning, 1.65 s**. The warning is
     joblib/loky's physical-core probe failing under the sandbox and falling back
     to logical cores. It did not affect test execution.
   - Original synthetic CLI: all four documented families, seed 42 — exit 0;
     reproduced the original README comparison, thresholds, and model version
     `lf-paysim-fraud-v1.0.0+fe79d61a`.
   - Corrected synthetic CLI: same input/families/seed — exit 0; results in item 5.
     Unit/integration-style Python tests also verify two-run determinism and
     save/load prediction parity.
   - `dotnet test Banking.sln --no-restore --verbosity minimal -m:1
     -p:UseSharedCompilation=false` — **88 unit + 171 integration + 5 architecture
     = 264 passed, 0 failed, 0 skipped**. Integration duration 1 m 20 s. SDK
     10.0.402/runtime 10.0.13; Debug configuration. Initial sandbox runs aborted
     because MSBuild/vstest communication sockets were denied. The approved retry
     with local sockets enabled passed. No additional Release run was performed.
   - `python3 -m pip check` — **No broken requirements found**. All seven installed
     direct pins exactly match `requirements.txt`: joblib 1.5.2, NumPy 2.3.1,
     pandas 2.3.2, pydantic 2.13.3, scikit-learn 1.8.0, SciPy 1.16.2, pytest 9.0.3.
     Python 3.13.7, macOS arm64. This checks compatibility, not a complete CVE audit.
   - `python3 -m pip wheel --no-index --no-deps --no-build-isolation
     --wheel-dir /private/tmp/ledgerforge-review-wheel ./ml` — wheel built.
     Installed with no dependency downloads into a temporary venv sharing installed
     dependencies; imported all public training exports from the installed wheel,
     loaded the corrected artifact successfully, and exercised the installed
     `ledgerforge-ml-train --help` entry point from outside the repository.
     A clean dependency install/Python-version matrix was not performed.
   - Fixture bytes exactly match the deterministic generator in conftest.
   - `git diff --check` and explicit whitespace checks of untracked ML files passed.
     Ordinary `git diff` alone does not cover this entirely untracked implementation.
   - Generated local 100,000-row dataset: all-four-family training exited 0, row
     count and dataset hash independently verified; no data was downloaded.

5. **Model evaluation validity**

   Both runs use 168 training rows (steps 1–14, 28 frauds), 36 validation rows
   (steps 15–17, 6 frauds), and 36 test rows (steps 18–20, 6 frauds).

   | Model | Corrected threshold | Validation AP / F1 | Test AP / F1 | Test TN/FP/FN/TP | Test Brier / ECE |
   | --- | --- | --- | --- | --- | --- |
   | Rule | 0.11 | 0.930556 / 0.857143 | 0.976190 / 0.923077 | 29/1/0/6 | 0.026446 / 0.065833 |
   | Logistic regression | 0.6835038060386277 | 1 / 1 | 1 / 1 | 30/0/0/6 | 0.003254 / 0.020510 |
   | Random forest | 0.3916250884240294 | 1 / 1 | 1 / 1 | 30/0/0/6 | 0.000240 / 0.007586 |
   | Histogram gradient boosting | 0.999892218539834 | 1 / 1 | 1 / 1 | 30/0/0/6 | 0.027742 / 0.027775 |

   Corrected run identity: `lf-paysim-fraud-v1.0.0+159b783e`.
   Input SHA-256: `86234f2f630529f4b4fba66c6457e0d45b1d6d0f4af818b025d9d4e824179a02`.
   Primary artifact SHA-256: `c611b362bfc1cb6b3883a05092bd7dd64cd0a67ee3a1d025b79f5253ba533023`.
   Local evidence: `ml/artifacts/review_original/metrics.json` and
   `ml/artifacts/review_corrected/metrics.json` (ignored generated artifacts).

   Corrected HGB now has six alerts instead of seven because candidate clipping no
   longer prevents selecting its validation-optimal threshold. Logistic validation
   F1 now matches the selection policy. Test precision/recall/FPR are respectively
   6/7, 1, 1/30 for the rule; 1, 1, 0 for each learned model. Learned models emit
   six alerts, the rule seven. AP means average precision, not trapezoidal PR area.

   Preprocessing is fitted only on training data. Labels, flagged labels, and new
   balances are excluded; raw participant identifiers are not memorized. Derived
   features are row-local, with no future history aggregation. A configured primary
   model is fixed before evaluating test results; no automatic test-based winner
   selection exists. A new regression flips only held-out test labels and confirms
   unchanged trained predictions, primary family, and threshold. Humans must not
   use the published test comparison to repeatedly select models on this same test.

   No probability calibrator is fitted: Brier/log-loss/ECE are diagnostics only.
   Class weighting handles imbalance mechanically but does not establish calibrated
   fraud probabilities. Six positives cannot support dependable recall claims, and
   zero false positives in thirty negatives cannot establish a low operational FPR.
   For perspective, an exact two-sided 95% binomial interval for 6/6 recall is about
   [54.1%, 100%]; 0/30 FPR is about [0%, 11.6%], even under independent trials.
   Temporal/account dependence makes that independence assumption questionable.
   Production validity requires representative prevalence, adequate positive counts,
   fixed time cutoffs, uncertainty estimates, and independent evaluation. If later
   calibrating, use a chronological training/calibration partition or appropriate
   forward validation; never fit a calibrator on the final test set.

6. **Security assessment**

   Appropriate for explicitly trusted local training output with protected storage.
   Inappropriate for untrusted model uploads. An attacker replacing both a model and
   its adjacent manifest can recompute the checksum. `trusted=True` acknowledges
   that boundary; an optional independent digest pin strengthens byte provenance but
   cannot make attacker-produced pickle data safe. Post-load metadata checks detect
   incompatibility, not executable payload safety. Missing/corrupt inputs and
   inference errors return explicit failure rather than an allow decision. There is
   no authentication/signing service, OS sandbox, resource limit, atomic multi-file
   publishing protocol, or formal dependency vulnerability scan. Dataset fingerprinting
   also assumes source files do not change between hashing and ingestion.
   This assessment follows the primary-source warning that pickle/joblib can execute
   arbitrary code and require compatible environments:
   [scikit-learn model persistence](https://scikit-learn.org/stable/model_persistence.html).

7. **Performance and memory**

   A generated 100,000-row, 7,161,108-byte fixture-derived CSV with unique participant
   IDs was used only for scaling mechanics. It repeats fixture feature patterns and
   cannot establish training quality or generalization.

   - Final isolated load/split/feature/threshold benchmark: 100,000 rows; DataFrame
     deep size 35,205,685 bytes; 70,000 x 22 dense training matrix 12,320,000 bytes;
     peak RSS **405,127,168 bytes (386.4 MiB)**. Load 0.6143 s, feature construction
     0.1813 s, separate 100,000-score threshold selection 0.0153 s.
   - Full four-model training/evaluation/artifact run: **3.1939 s**, peak RSS
     **450,822,144 bytes (430 MiB)**, exit 0. This is a measured result for repeated
     synthetic patterns, not a forecast for diverse canonical PaySim data.
   - At six million rows, the same stored DataFrame representation alone scales to
     roughly 2.11 GB, before its construction dictionaries, copies, or models.
     Twenty-two float64 features across all rows require another 1.056 GB per dense
     representation. Several representations coexist; row dictionaries and index
     sets add substantial Python overhead. Extrapolating RSS linearly is unreliable,
     but there is insufficient safety margin to endorse a 16 GB full-data run.
   - Splitting remains O(number_of_steps squared), acceptable for the intended
     hourly PaySim domain, not arbitrary millions of distinct timestamps.
   - Prioritize compact typed ingestion without a full list of per-row dictionaries,
     fewer copies, bounded prediction/evaluation batches, then columnar staging if
     repeated experiments justify it. Sample only the training period if needed,
     preserving temporal ordering and natural validation/test prevalence. Prefix
     `--max-rows` may include too few hours/classes to split; it is not representative
     time-spanning sampling. CSV chunking alone does not make RF/HGB/logistic fitting
     out of core. Do not introduce new frameworks just to address this review.

8. **Integration boundaries and remaining limitations**

   All changes are under `ml/`; no .NET financial files or migrations changed.
   The ML code has no database client, ledger mutation, financial service call, or
   application hook. PredictionResult enforces advisory-only/NONE metadata, which
   does not itself constrain what a future caller might choose to do.

   Local PR #4 merge commit `c972eb1` changes only `.github/workflows/ci.yml`, root
   `README.md`, `scripts/test_verify_release.py`, and `scripts/verify-release.sh`.
   None overlaps this ML implementation. This worktree intentionally remains on the
   specified older base; no merge/rebase or combined post-PR-4 test run was attempted.
   The operation-tracing worktree was neither switched to nor modified.

   A future .NET adapter can consume the structured result contract through a
   deliberately designed boundary, but none exists yet. It must establish feature
   parity, step/time origin, participant-role mapping, fresh balance snapshots,
   timeout/failure handling, and the supported transaction-type policy. Unavailable
   destination balances require a model trained with destination signals disabled;
   the current schema still requires an explicit 0.0 placeholder. An eventually
   consistent balance read model may be stale relative to authorization. Most
   PaySim transaction types are not currently executed by LedgerForge's importer;
   source-CSV training avoids the committed-transfer database's selection bias.

   Source column compatibility is verified against the repository's parser, not a
   full canonical CSV. Strict ingestion rejects amount <= 0, out-of-range balances,
   unsupported categories, malformed identifiers, or non-monotonic steps. A source
   containing such rows will fail rather than silently train on a filtered subset;
   do not claim unrestricted compatibility with every PaySim export.

   No canonical PaySim download, large-scale training, external drift evaluation,
   reliable probability calibration, deployment benchmark, concurrency/reload test,
   CVE scan, or clean multi-Python dependency installation was performed. Transitive
   dependency versions are not fully locked. The README's speculative ONNX/service
   options were not implemented.

9. **Changed-file summary relative to review entry**

   - `src/ledgerforge_ml/data.py`: canonical numeric validation, duplicate-event
     policy, stronger in-memory validation, bounded step parsing.
   - `src/ledgerforge_ml/splits.py`: label-independent cutoffs and post-split class
     validation; positive integer/binary input checks.
   - `src/ledgerforge_ml/evaluate.py`: scalable exact threshold search, full precision,
     strict FPR constraints, binary-label/single-class validation.
   - `src/ledgerforge_ml/features.py`: schema precision/type checks, rule baseline
     destination flag and classifier mixin order.
   - `src/ledgerforge_ml/train.py`: version identity and temporal HGB configuration.
   - `src/ledgerforge_ml/predict.py`: explicit artifact trust, path/digest/version/
     metadata checks, strict numeric validation and invalid-output handling.
   - `tests/test_adversarial_review.py`: new independent regression cases.
   - `tests/conftest.py`, `tests/test_predict.py`, `tests/test_train_and_evaluate.py`:
     shared training fixture and explicit local-artifact trust acknowledgement.
   - `README.md`: corrected results, security/scaling/evaluation/integration limits.
   - `REVIEW.md`: this review. Other original ML source/config/fixture files are
     unchanged. Generated artifacts/build outputs remain ignored, not deliverables
     for committing. No dependency declaration was changed.

10. **Approval disposition**

    Approve the reviewed changes for an offline portfolio foundation commit, with
    the stated limits retained. Do not present fixture scores as evidence of
    production effectiveness, accept untrusted model artifacts, or promise full
    PaySim training on the target laptop. No commit or publication was performed.
