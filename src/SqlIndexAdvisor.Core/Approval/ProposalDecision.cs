using SqlIndexAdvisor.Core.Validation;

namespace SqlIndexAdvisor.Core.Approval;

public sealed record ProposalDecision(ProposalValidation Proposal, DecisionOutcome Outcome);
