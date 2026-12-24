"""How to14/mover.py rewrites the project files.

    python3 compat-lab/probe/tests/test_mover.py
"""
import os
import re
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "to14"))

import mover  # noqa: E402

PROJECT = """<Project>
  <PackageReference Include="AutoMapper" Version="12.0.0" />
  <PackageReference Include="AutoMapper.Extensions.Microsoft.DependencyInjection" Version="12.0.0" />
  <PackageReference Include="AutoMapper.Extensions.ExpressionMapping" Version="6.0.1" />
  <PackageReference Include="AutoMapper.Collection.EntityFrameworkCore" Version="9.0.0" />
</Project>
"""


class MoverTests(unittest.TestCase):
    def move(self, **options):
        with tempfile.TemporaryDirectory() as folder:
            path = os.path.join(folder, "a.csproj")
            with open(path, "w") as sink:
                sink.write(PROJECT)
            mover.main(folder, os.path.join(folder, "report.json"), **options)
            with open(path) as source:
                text = source.read()
        return re.findall(r'Include="([^"]+)" Version="([^"]+)"', text), text

    def test_the_drop_in_also_replaces_the_packages_it_contains(self):
        references, text = self.move(drop_in="3.0.0")
        self.assertEqual([("Mapsicle.Compat", "3.0.0")] * 3 + [("AutoMapper.Collection.EntityFrameworkCore", "9.0.0")], references)
        for name in ("AutoMapper", "AutoMapper.Extensions.ExpressionMapping"):
            self.assertIn("'%%(Filename)' == '%s'" % name, text)

    def test_version_14_leaves_those_packages_alone(self):
        references, text = self.move()
        self.assertEqual([("AutoMapper", "14.0.0")] * 2 + [("AutoMapper.Extensions.ExpressionMapping", "6.0.1"),
                                                           ("AutoMapper.Collection.EntityFrameworkCore", "9.0.0")], references)
        self.assertNotIn("Target", text)


if __name__ == "__main__":
    unittest.main(verbosity=2)
