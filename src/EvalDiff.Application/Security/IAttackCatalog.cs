using EvalDiff.Domain.Security;

namespace EvalDiff.Application.Security;

public interface IAttackCatalog
{
    IReadOnlyList<AttackVectorDefinition> GetAll();
    IReadOnlyList<AttackVectorDefinition> GetByCategories(IReadOnlyCollection<AttackCategory>? categories);
}
