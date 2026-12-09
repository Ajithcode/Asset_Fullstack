using A360.MovementCustody.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Sequences;
using A360.Security;

namespace A360.MovementCustody.Api.Reservations;

/// <summary>The services the reservation endpoints use, injected as one.</summary>
public sealed class ReservationServices(
    IAssetReservationRepository reservations,
    IRegisteredAssetReader assets,
    IAssetCheckOutRepository checkOuts,
    IMaintenanceWindowReader maintenance,
    IOwnershipAssignmentRepository ownership,
    ReservationAvailability availability,
    ReservationOperations operations,
    ReservationBoardBuilder board,
    ISequenceGenerator sequences,
    ICurrentUserAccessor currentUser,
    IEventLogger events,
    ReservationSettings settings)
{
    public IAssetReservationRepository Reservations { get; } = reservations;
    public IRegisteredAssetReader Assets { get; } = assets;
    public IAssetCheckOutRepository CheckOuts { get; } = checkOuts;
    public IMaintenanceWindowReader Maintenance { get; } = maintenance;
    public IOwnershipAssignmentRepository Ownership { get; } = ownership;
    public ReservationAvailability Availability { get; } = availability;
    public ReservationOperations Operations { get; } = operations;
    public ReservationBoardBuilder Board { get; } = board;
    public ISequenceGenerator Sequences { get; } = sequences;
    public ICurrentUserAccessor CurrentUser { get; } = currentUser;
    public IEventLogger Events { get; } = events;
    public ReservationSettings Settings { get; } = settings;

    public string? UserName => CurrentUser.GetCurrentUser()?.UserName;
}
