- `Mapsicle.EntityFramework`: `ProjectTo` selected the stored column for a member configured with
  `ResolveUsing` or `Condition`. With `ForMember(d => d.Password, o => o.ResolveUsing(_ => "***"))`
  the projection returned the password, and a member whose `Condition` was false came back filled,
  at the top level, in a nested pair and in a collection element, while `Map` on the same
  configuration returned the mask and nothing. Anyone projecting through a configuration that
  masks or withholds a member with either was affected. Both are delegates and cannot be put in a
  query, so such a member is now left out of the projection and keeps the value the destination
  type gives it. `Mapper.Logger` names each one. **A member with a `Condition` that would have
  been true is left out too**, since the query cannot ask it. Use `MapFrom` with an expression for
  a member that has to be projected.
- `Mapsicle.Audit` and `Mapsicle.NamingConventions`: a fluent mapper wrapped in `CachedMapper` was
  treated as having no configuration. `MapWithAudit` reported a member the pair ignores as mapped
  and put its source value, a password for example, in the audit entry. `MapWithConvention` copied
  the ignored member into the result. Both now read the configuration of the mapper that
  `CachedMapper` wraps. Not covered: an `IMapper` wrapper of your own. Neither package can see
  the configuration behind one, so pass the fluent mapper or a `CachedMapper` to these two calls.
