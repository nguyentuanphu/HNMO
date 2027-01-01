import pathlib
import unittest


BUILDER = pathlib.Path(__file__).resolve().with_name("build-pgdata-template.sh")


class PgDataTemplateBuilderTests(unittest.TestCase):
    def test_builder_enforces_deterministic_vacuum_zero_rows_and_meta_schema(self) -> None:
        text = BUILDER.read_text(encoding="utf-8")
        for required in (
            "initdb",
            "--encoding=UTF8",
            "--locale=C",
            "--username=hnmo_bootstrap",
            "--auth-host=scram-sha-256",
            "VACUUM (FREEZE, ANALYZE);",
            "CHECKPOINT;",
            'data.\\"Account\\"',
            'data.\\"Character\\"',
            'admin.\\"UserRole\\"',
            "pg_ctl",
            "stop -m fast",
            "postmaster.pid",
            "--sort=name --owner=0 --group=0 --numeric-owner",
            "pgdata-template.tar.zst",
            "pgdata-template.meta.json",
            '"schemaVersion": 1',
            '"uncompressedBytes":',
        ):
            self.assertIn(required, text, f"Missing builder invariant: {required}")


if __name__ == "__main__":
    unittest.main()
