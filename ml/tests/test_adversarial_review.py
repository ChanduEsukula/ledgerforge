"""Independent review regressions for held-out data and artifact trust boundaries."""
import hashlib
import json
import shutil

import joblib
import numpy as np
import pandas as pd
import pytest

from ledgerforge_ml.data import EXPECTED_PAYSIM_HEADER, PaySimDataValidationError, load_paysim_csv
from ledgerforge_ml.evaluate import evaluate_model_predictions, select_threshold_on_validation
from ledgerforge_ml.features import build_feature_pipeline, select_preauth_columns
from ledgerforge_ml.predict import FraudPredictor, ModelLoadError, PredictionStatus
from ledgerforge_ml.splits import SplitError, chronological_train_val_test_split
from ledgerforge_ml.train import TrainingConfig, _build_model_estimator, _compute_deterministic_model_version


TX = dict(step=19, type='TRANSFER', amount=50.0, nameOrig='C1', oldbalanceOrg=100.0,
          nameDest='C2', oldbalanceDest=0.0)


@pytest.mark.parametrize('number', ['1e2', '1_00', '+50', 'NaN', 'Infinity', '1e-3'])
def test_csv_rejects_noncanonical_numbers(tmp_path, number):
    p = tmp_path / 'bad.csv'
    p.write_text(EXPECTED_PAYSIM_HEADER + '\n' +
                 f'1,TRANSFER,{number},C1,100.00,50.00,C2,0.00,50.00,0,0\n')
    with pytest.raises(PaySimDataValidationError):
        load_paysim_csv(p)


@pytest.mark.parametrize('conflict', [False, True])
def test_duplicate_and_conflicting_events_rejected(tmp_path, conflict):
    row = '1,TRANSFER,50.00,C1,100.00,50.00,C2,0.00,50.00,0,0'
    other = row.rsplit(',', 2)[0] + ',1,0' if conflict else row
    p = tmp_path / 'duplicates.csv'
    p.write_text(EXPECTED_PAYSIM_HEADER + '\n' + row + '\n' + other + '\n')
    with pytest.raises(PaySimDataValidationError, match='Duplicate or conflicting'):
        load_paysim_csv(p)


def test_split_boundaries_independent_of_future_labels(paysim_fixture_csv_path):
    df = load_paysim_csv(paysim_fixture_csv_path).dataframe
    base = chronological_train_val_test_split(df)
    df.loc[df.step.between(15, 17), 'isFraud'] = 0
    # The former implementation moved the validation boundary to find fraud.
    with pytest.raises(SplitError, match='Fixed validation split'):
        chronological_train_val_test_split(df)
    changed = chronological_train_val_test_split(df, require_both_classes_per_split=False)
    assert changed.manifest.train_max_step_cutoff == base.manifest.train_max_step_cutoff
    assert changed.manifest.val_max_step_cutoff == base.manifest.val_max_step_cutoff


@pytest.mark.parametrize('labels', [[0] * 10, [1] * 10])
def test_single_class_validation_rejected(labels):
    with pytest.raises(ValueError, match='both classes'):
        select_threshold_on_validation(labels, [0.5] * 10)


def test_threshold_roundtrip_and_low_probability_imbalance():
    y = np.array([0] * 9999 + [1])
    p = np.array([0.00001] * 9999 + [0.000123456789])
    policy = select_threshold_on_validation(y, p)
    restored = json.loads(json.dumps(policy.to_dict()))
    metrics = evaluate_model_predictions(y, p, threshold=restored['selected_threshold'],
                                         model_name='adversarial', split_name='validation')
    assert policy.validation_f1 == metrics.f1_score == 1
    assert 0 <= policy.review_threshold <= policy.selected_threshold


def test_fpr_constraint_is_never_silently_relaxed():
    with pytest.raises(ValueError, match='No threshold'):
        select_threshold_on_validation([0, 1], [1, 1],
            strategy='validation_fpr_constrained_recall', max_fpr=0)


def test_fractional_labels_are_not_silently_truncated():
    with pytest.raises(ValueError, match='binary'):
        select_threshold_on_validation([0, 1.5], [0.1, 0.8])


def test_known_category_absent_in_training_is_supported(paysim_fixture_csv_path):
    X = select_preauth_columns(load_paysim_csv(paysim_fixture_csv_path).dataframe)
    pipe = build_feature_pipeline().fit(X[X.type != 'DEBIT'])
    assert np.isfinite(pipe.transform(X[X.type == 'DEBIT'])).all()


@pytest.fixture
def artifact_copy(trained_artifact_dir, tmp_path):
    dest = tmp_path / 'artifact'
    shutil.copytree(trained_artifact_dir, dest)
    return dest


def update_manifest(dest, **changes):
    p = dest / 'manifest.json'
    doc = json.loads(p.read_text())
    doc.update(changes)
    p.write_text(json.dumps(doc))


def test_untrusted_artifact_never_deserialized(trained_artifact_dir, monkeypatch):
    def fail(*args, **kwargs):
        pytest.fail('Untrusted artifact reached joblib.load')
    monkeypatch.setattr(joblib, 'load', fail)
    with pytest.raises(ModelLoadError, match='arbitrary code'):
        FraudPredictor.from_artifact_dir(trained_artifact_dir)


@pytest.mark.parametrize('path', ['../outside.joblib', '/tmp/outside.joblib'])
def test_path_escape_rejected_before_loading(artifact_copy, path):
    update_manifest(artifact_copy, artifact_file=path)
    with pytest.raises(ModelLoadError, match='relative path|escapes'):
        FraudPredictor.from_artifact_dir(artifact_copy, trusted=True)


def test_symlink_escape_rejected(artifact_copy, tmp_path):
    external = tmp_path / 'outside.joblib'
    shutil.copyfile(artifact_copy / 'model.joblib', external)
    (artifact_copy / 'model.joblib').unlink()
    (artifact_copy / 'model.joblib').symlink_to(external)
    with pytest.raises(ModelLoadError, match='escapes'):
        FraudPredictor.from_artifact_dir(artifact_copy, trusted=True)


@pytest.mark.parametrize('change', [
    {'artifact_format_version': 'future-v999'}, {'feature_schema_version': 'future-v999'},
    {'artifact_file': None}, {'artifact_sha256': 'z' * 64}, {'dependencies': {}},
    {'selected_threshold': 0.9}, {'model_version': None},
])
def test_malformed_manifest_fails_closed(artifact_copy, change):
    update_manifest(artifact_copy, **change)
    with pytest.raises(ModelLoadError):
        FraudPredictor.from_artifact_dir(artifact_copy, trusted=True)
    assert not FraudPredictor.try_load(artifact_copy, trusted=True).is_ready


@pytest.mark.parametrize('key,value', [
    ('artifact_format_version', 'future'), ('feature_schema_version', 'future'),
    ('supported_transaction_types', 'TRANSFER'), ('permitted_preauth_columns', []),
    ('threshold_policy', {'selected_threshold': .01, 'review_threshold': float('nan')}),
])
def test_corrupted_payload_metadata_rejected(artifact_copy, key, value):
    p = artifact_copy / 'model.joblib'
    payload = joblib.load(p)  # Locally trained fixture is trusted.
    payload[key] = value
    joblib.dump(payload, p)
    update_manifest(artifact_copy, artifact_sha256=hashlib.sha256(p.read_bytes()).hexdigest())
    with pytest.raises(ModelLoadError):
        FraudPredictor.from_artifact_dir(artifact_copy, trusted=True)


def test_external_digest_pin_cannot_be_overridden_by_manifest(artifact_copy):
    with pytest.raises(ModelLoadError, match='SHA-256 mismatch'):
        FraudPredictor.from_artifact_dir(artifact_copy, trusted=True, expected_artifact_sha256='0' * 64)


@pytest.mark.parametrize('contents', ['[]', '{broken'])
def test_invalid_manifest_json(artifact_copy, contents):
    (artifact_copy / 'manifest.json').write_text(contents)
    with pytest.raises(ModelLoadError):
        FraudPredictor.from_artifact_dir(artifact_copy, trusted=True)


def test_corrupt_binary_even_with_matching_checksum(artifact_copy):
    p = artifact_copy / 'model.joblib'
    p.write_bytes(b'not a pickle')
    update_manifest(artifact_copy, artifact_sha256=hashlib.sha256(p.read_bytes()).hexdigest())
    with pytest.raises(ModelLoadError, match='deserialize'):
        FraudPredictor.from_artifact_dir(artifact_copy, trusted=True)


@pytest.mark.parametrize('filename', ['manifest.json', 'model.joblib'])
def test_missing_artifacts(artifact_copy, filename):
    (artifact_copy / filename).unlink()
    assert not FraudPredictor.try_load(artifact_copy, trusted=True).is_ready


@pytest.mark.parametrize('field,value', [
    ('amount', 123456.789), ('amount', float('inf')), ('amount', True),
    ('amount', []), ('oldbalanceOrg', None), ('step', '19'), ('step', True),
    ('step', 2**80), ('nameOrig', 123),
])
def test_prediction_input_types(trained_artifact_dir, field, value):
    predictor = FraudPredictor.from_artifact_dir(trained_artifact_dir, trusted=True)
    result = predictor.predict_transaction({**TX, field: value})
    assert result.status == PredictionStatus.INVALID_INPUT
    assert result.probability_score is None


class BrokenModel:
    def __init__(self, output):
        self.output = output

    def predict_proba(self, X):
        if self.output == 'raise':
            raise RuntimeError('broken model')
        return self.output


@pytest.mark.parametrize('output', ['raise', [[.2, float('nan')]], [[-.2, 1.2]], [[.1, .2]], [[.5]]])
def test_invalid_model_outputs_are_errors(trained_artifact_dir, output):
    predictor = FraudPredictor.from_artifact_dir(trained_artifact_dir, trusted=True)
    predictor._pipeline = BrokenModel(output)
    result = predictor.predict_transaction(TX)
    assert result.status == PredictionStatus.MODEL_ERROR
    assert result.probability_score is None


def test_rule_baseline_no_destination_balance(paysim_fixture_csv_path):
    X = select_preauth_columns(load_paysim_csv(paysim_fixture_csv_path).dataframe)
    model = _build_model_estimator('rule_baseline', seed=42, include_dest_balance=False).fit(X)
    changed = X.assign(oldbalanceDest=99999.0)
    np.testing.assert_array_equal(model.predict_proba(X), model.predict_proba(changed))


def test_model_version_includes_data_limit_and_constraint():
    common = dict(data_path='input.csv', output_dir='output')
    versions = [_compute_deterministic_model_version(dataset_sha256='a' * 64,
                config=config, primary_model_name='random_forest') for config in (
                TrainingConfig(**common), TrainingConfig(**common, max_rows=100),
                TrainingConfig(**common, max_fpr=.01))]
    assert len(set(versions)) == 3


@pytest.mark.parametrize('field,value', [('nameDest', 'X1'), ('amount', 123.456), ('step', True)])
def test_in_memory_validation_matches_scoring_contract(paysim_fixture_csv_path, field, value):
    from ledgerforge_ml.data import validate_paysim_dataframe
    df = load_paysim_csv(paysim_fixture_csv_path).dataframe.iloc[:1].copy()
    df[field] = value
    with pytest.raises(PaySimDataValidationError):
        validate_paysim_dataframe(df)


def test_test_labels_do_not_select_model_or_threshold(paysim_fixture_csv_path, tmp_path):
    from ledgerforge_ml.train import run_training_pipeline
    df = pd.read_csv(paysim_fixture_csv_path)
    changed = df.copy()
    changed.loc[changed.step >= 18, 'isFraud'] = 1 - changed.loc[changed.step >= 18, 'isFraud']
    results = []
    for name, frame in [('base', df), ('changed', changed)]:
        path = tmp_path / f'{name}.csv'
        frame.to_csv(path, index=False, float_format='%.2f')
        result = run_training_pipeline(TrainingConfig(data_path=str(path), output_dir=str(tmp_path/name),
                  models=('logistic_regression',), primary_model='logistic_regression'))
        results.append(result)
    assert results[0].selected_threshold == results[1].selected_threshold
    assert results[0].primary_model_name == results[1].primary_model_name
    a = FraudPredictor.from_artifact_dir(tmp_path/'base', trusted=True)
    b = FraudPredictor.from_artifact_dir(tmp_path/'changed', trusted=True)
    assert a.predict_transaction(TX).probability_score == b.predict_transaction(TX).probability_score
    assert results[0].model_results['logistic_regression'].test_metrics.f1_score != results[1].model_results['logistic_regression'].test_metrics.f1_score
