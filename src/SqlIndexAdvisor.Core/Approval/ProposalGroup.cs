using SqlIndexAdvisor.Core.Collection;
using SqlIndexAdvisor.Core.Validation;

namespace SqlIndexAdvisor.Core.Approval;

public sealed record ProposalGroup(QualifiedName Table, string? LeadingColumn, IReadOnlyList<ProposalValidation> Proposals);
