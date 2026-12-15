using System.Runtime.CompilerServices;

// 迁移失败路径的回归测试程序（scripts/v1/migration-harness）需要直接调用 internal 的 Migration API。
[assembly: InternalsVisibleTo("RstcMigrationHarness")]
