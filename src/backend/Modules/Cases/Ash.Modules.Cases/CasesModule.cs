using Ash.Infrastructure.Jobs;
using Ash.Modules.Cases.Application;
using Ash.Modules.Cases.Application.Jobs;
using Ash.Modules.Cases.Application.Agenda;
using Ash.Modules.Cases.Application.ArchiveDossier;
using Ash.Modules.Cases.Application.AssignJurist;
using Ash.Modules.Cases.Application.AssignLawyers;
using Ash.Modules.Cases.Application.ChangeJudge;
using Ash.Modules.Cases.Application.ChangeObject;
using Ash.Modules.Cases.Application.DelegateCase;
using Ash.Modules.Cases.Application.Assistants;
using Ash.Modules.Cases.Application.Dashboard;
using Ash.Modules.Cases.Application.Search;
using Ash.Modules.Cases.Application.FilterOptions;
using Ash.Modules.Cases.Application.SetCategory;
using Ash.Modules.Cases.Application.SetPriority;
using Ash.Modules.Cases.Application.SetSecurityMeasure;
using Ash.Modules.Cases.Application.SetSuspension;
using Ash.Modules.Cases.Application.UpdateCaseData;
using Ash.Modules.Cases.Application.GetCase;
using Ash.Modules.Cases.Application.Hearings;
using Ash.Modules.Cases.Application.GetHistory;
using Ash.Modules.Cases.Application.ListCases;
using Ash.Modules.Cases.Application.Parties;
using Ash.Modules.Cases.Application.RecordDecision;
using Ash.Modules.Cases.Application.RegisterCase;
using Ash.Modules.Cases.Application.UpdateDecision;
using Ash.Modules.Cases.Application.RegisterNextLevel;
using Ash.Modules.Cases.Application.RegistrationSearch;
using Ash.Modules.Cases.Application.TransferLawyer;
using Ash.Modules.Cases.Contracts;
using Ash.Modules.Cases.Endpoints;
using Ash.Modules.Cases.Infrastructure;
using Ash.Modules.Cases.Infrastructure.Access;
using Ash.Modules.Cases.Infrastructure.History;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Ash.Modules.Cases;

public static class CasesModule
{
	public static IServiceCollection AddCasesModule(this IServiceCollection services, IConfiguration configuration)
	{
		services.AddScoped<CasesDbContext>();
		services.AddScoped<CaseAccessService>();
		services.AddScoped<ICaseAssignmentCounts, CaseAssignmentCounts>();
		services.AddScoped<IHistoryWriter, HistoryWriter>();
		services.AddScoped<ICaseAccessService>(sp => sp.GetRequiredService<CaseAccessService>());
		services.AddScoped<PartyWriter>();
		services.AddScoped<PartyResolver>();
		services.AddScoped<PartyCaseGate>();
		services.AddScoped<PartyViews>();
		services.AddScoped<CaseRegistrationSupport>();
		services.AddScoped<RegisterCaseHandler>();
		services.AddScoped<NextLevelGate>();
		services.AddScoped<RegisterNextLevelHandler>();
		services.AddScoped<NextLevelPreviewHandler>();
		services.AddScoped<Application.RegistrationSearch.RegistrationSummaryHandler>(); // task 054d
		services.AddScoped<NotifyNotClosedHandler>();
		services.AddScoped<CaseListQueryBuilder>();
		services.AddScoped<CaseListSpecialFactory>();
		services.AddScoped<ListCasesHandler>();
		services.AddScoped<CaseTabsHandler>();
		services.AddScoped<GetCaseHandler>();
		services.AddScoped<GetHistoryHandler>();
		services.AddScoped<RegistrationSearchHandler>();
		// task 053m: the filter metadata of the case list (GET /api/filters/cases)
		services.AddScoped<Ash.SharedKernel.Filters.ITableFilterSource, CaseListFilterSource>();
		// task 053j: "Zyra që e ndjek" of the registration forms
		services.AddScoped<RegistrationOfficesHandler>();
		services.AddScoped<ListPartiesHandler>();
		services.AddScoped<AddPartyHandler>();
		services.AddScoped<UpdatePartyHandler>();
		services.AddScoped<RemovePartyHandler>();
		services.AddScoped<OfficeLawyers>();
		services.AddScoped<AssignableLawyersHandler>();
		services.AddScoped<FilterOptionsHandler>();
		services.AddScoped<AssignLawyersHandler>();
		services.AddScoped<TransferLawyerHandler>();
		services.AddScoped<FirstDataEntry>();
		services.AddScoped<ICaseActivity, CaseActivity>();
		services.AddScoped<ICaseLookup, CaseLookup>();
		services.AddScoped<CaseDataGate>();
		services.AddScoped<UpdateClaimHandler>();
		services.AddScoped<SetCategoryHandler>();
		services.AddScoped<SetSuspensionHandler>();
		services.AddScoped<SetSecurityMeasureHandler>();
		services.AddScoped<SetPriorityHandler>();
		// task 053q: legal assistants per case, added / removed by the primary lawyer
		services.AddScoped<AssignableAssistantsHandler>();
		services.AddScoped<AddAssistantHandler>();
		services.AddScoped<RemoveAssistantHandler>();
		services.AddScoped<InstitutionJurists>();
		services.AddScoped<AssignableJuristsHandler>();
		services.AddScoped<AssignJuristHandler>();
		services.AddScoped<DelegateCaseHandler>();
		services.AddScoped<UndelegateCaseHandler>();
		// feedback 26.11.2026 item 1: undo / return an assignment
		services.AddScoped<Application.AssignmentReturns.RevokeLawyerHandler>();
		services.AddScoped<Application.AssignmentReturns.ReturnAssignmentHandler>();
		services.AddScoped<Application.AssignmentReturns.ReturnToRegistryHandler>();
		services.AddScoped<Application.AssignmentReturns.ChangeOfficeHandler>();
		services.AddScoped<Application.AssignmentReturns.ReturnDelegationHandler>();
		services.AddScoped<ChangeJudgeHandler>();
		services.AddScoped<ChangeObjectHandler>();
		services.AddScoped<HearingWriter>();
		services.AddScoped<ListHearingsHandler>();
		services.AddScoped<NewHearingDefaultsHandler>();
		services.AddScoped<AddHearingHandler>();
		services.AddScoped<UpdateHearingHandler>();
		services.AddScoped<CompleteHearingHandler>();
		services.AddScoped<DecisionSupport>();
		services.AddScoped<RecordDecisionHandler>();
		services.AddScoped<UpdateDecisionHandler>();
		// task 053d: the Monitor's "Mbikëqyrja"
		services.AddScoped<Application.Supervision.SupervisionHandlers>();
		services.AddScoped<Ash.SharedKernel.Filters.ITableFilterSource, Application.Supervision.SupervisionFilterSource>(); // task 053m
		services.AddScoped<ArchiveDossierHandler>();
		services.AddScoped<AgendaQueryBuilder>();
		services.AddScoped<GetAgendaHandler>();
		services.AddScoped<CaseSearch>();
		// task 042: the scope and the search for the reports (rendered as SQL there)
		services.AddScoped<ICaseSearchSql, CaseSearchSqlProvider>();
		services.AddScoped<ICaseScope, CaseScope>();
		services.AddScoped<GlobalSearchHandler>();
		services.AddScoped<DashboardWidgets>();
		services.AddScoped<CarriedWorkload>();
		services.AddScoped<DashboardHandler>();
		services.AddScheduledJob<DataReminderJob>();
		services.AddScheduledJob<HearingReminderJob>();
		return services;
	}

	public static IEndpointRouteBuilder MapCasesEndpoints(this IEndpointRouteBuilder endpoints)
	{
		return endpoints.MapCaseRegistration().MapCaseParties().MapCaseList().MapCaseDetail().MapCaseAssignment()
			.MapCaseData().MapCaseInstitutions().MapCaseHearings().MapAgenda().MapCaseDecision().MapDossiers().MapDashboard().MapSearch()
			.MapSupervisions();
	}
}
